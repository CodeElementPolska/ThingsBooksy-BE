using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using ThingsBooksy.Shared.Abstractions.Events.ManagementGroups;
using ThingsBooksy.Shared.Abstractions.Events.Users;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Shared.IntegrationTests.Data;

/// <summary>A stored event (outbox row) of a publishing module, story 017 data-model.md.</summary>
public sealed record OutboxEntry(Guid Id, string? Name, string? Type, string? Data, DateTime? SentAt)
{
    /// <summary>
    /// True when the row carries the event type <paramref name="eventTypeName"/> (e.g. "GroupMemberAdded"),
    /// in its CLR type name or its message name (casing, '_' and '-' ignored).
    /// </summary>
    public bool IsEvent(string eventTypeName)
    {
        var wanted = ModuleDataAccess.Normalize(eventTypeName);
        return ModuleDataAccess.Normalize(Type).Contains(wanted) || ModuleDataAccess.Normalize(Name).Contains(wanted);
    }

    /// <summary>True when the serialized event contains every value (case-insensitive).</summary>
    public bool PayloadContains(params string[] values)
        => values.All(v => (Data ?? string.Empty).Contains(v, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A processed-event record (inbox row) of a receiving module, story 017 data-model.md.</summary>
public sealed record InboxEntry(
    Guid Id,
    string? Name,
    DateTime? ProcessedAt,
    int Attempts,
    string? LastError,
    DateTime? NextAttemptAt,
    DateTime? FailedAt);

/// <summary>An event-fed copy <c>ReadModel&lt;TData&gt;</c> (Id, Version, Data), story 017 FR-007.</summary>
public sealed record ReadModelRow<TData>(Guid Id, long Version, TData Data);

/// <summary>A ManagementGroups group seeded through EF (owner + member rows).</summary>
public sealed record SeededManagementGroup(Guid GroupId, Guid OwnerId, long Version, IReadOnlyList<Guid> MemberIds)
{
    /// <summary>The group's state as ManagementGroups sees it (GroupState of contracts/events.md).</summary>
    public GroupState State => new(OwnerId, MemberIds, false);
}

/// <summary>
/// Cross-module data access for the story 017 acceptance tests: reads and seeds data of a module
/// through that module's own DbContext (EF Core, the module's entity factories) without a compile-time
/// reference to the module's types, so a test of one module never imports another module's types.
///
/// Types are found by name at runtime (DbContext "{Module}DbContext", entities from the DbContext
/// model); read-model copies are found by their base type <c>ReadModel&lt;TData&gt;</c>. Every read
/// ignores query filters (it reads through the model directly, with no filtered query).
///
/// Works against any host of the application (the shared fixture or a second host on another
/// database): pass that host's root <see cref="IServiceProvider"/>.
/// </summary>
public sealed class ModuleDataAccess
{
    public const string Users = "Users";
    public const string ManagementGroups = "ManagementGroups";
    public const string Resources = "Resources";

    private const BindingFlags AnyStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    private const BindingFlags AnyInstance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    private readonly IServiceProvider _services;

    public ModuleDataAccess(IServiceProvider services) => _services = services;

    // ---------------------------------------------------------------------------------------------
    // Outbox / inbox
    // ---------------------------------------------------------------------------------------------

    public Task<IReadOnlyList<OutboxEntry>> GetOutboxAsync(string module)
        => WithContextAsync(module, db =>
        {
            var rows = Enumerate(GetSetProperty(db, "Outbox"));
            IReadOnlyList<OutboxEntry> result = rows.Select(r => new OutboxEntry(
                    Get<Guid>(r, "Id"),
                    GetOptional<string>(r, "Name"),
                    GetOptional<string>(r, "Type"),
                    GetOptional<string>(r, "Data"),
                    GetDateTime(r, "SentAt")))
                .ToList();
            return Task.FromResult(result);
        });

    public Task<IReadOnlyList<InboxEntry>> GetInboxAsync(string module)
        => WithContextAsync(module, db =>
        {
            var rows = Enumerate(GetSetProperty(db, "Inbox"));
            IReadOnlyList<InboxEntry> result = rows.Select(r => new InboxEntry(
                    Get<Guid>(r, "Id"),
                    GetOptional<string>(r, "Name"),
                    GetDateTime(r, "ProcessedAt"),
                    Convert.ToInt32(GetRequired(r, "Attempts")),
                    GetOptional<string>(r, "LastError"),
                    GetDateTime(r, "NextAttemptAt"),
                    GetDateTime(r, "FailedAt")))
                .ToList();
            return Task.FromResult(result);
        });

    public async Task<InboxEntry?> GetInboxEntryAsync(string module, Guid messageId)
        => (await GetInboxAsync(module)).SingleOrDefault(e => e.Id == messageId);

    /// <summary>The stored event of <paramref name="eventTypeName"/> whose payload contains every value.</summary>
    public async Task<OutboxEntry?> FindOutboxMessageAsync(string module, string eventTypeName, params string[] payloadContains)
        => (await GetOutboxAsync(module)).SingleOrDefault(o => o.IsEvent(eventTypeName) && o.PayloadContains(payloadContains));

    /// <summary>
    /// Waits until the publishing module has stored the event of <paramref name="eventTypeName"/> whose
    /// payload contains every value; fails the test when it never appears.
    /// </summary>
    public async Task<OutboxEntry> WaitForOutboxMessageAsync(string module, string eventTypeName, params string[] payloadContains)
    {
        var entry = await Eventually.WaitForAsync(() => FindOutboxMessageAsync(module, eventTypeName, payloadContains));
        Assert.True(entry is not null,
            $"No {eventTypeName} event containing [{string.Join(", ", payloadContains)}] was stored for delivery by {module}.");
        return entry!;
    }

    /// <summary>
    /// Waits until the receiving module's inbox row for <paramref name="messageId"/> satisfies
    /// <paramref name="condition"/>; returns the last row seen (null when no row was ever written).
    /// </summary>
    public async Task<InboxEntry?> WaitForInboxEntryAsync(string module, Guid messageId, Func<InboxEntry, bool> condition, TimeSpan? timeout = null)
    {
        InboxEntry? last = null;
        await Eventually.WaitUntilAsync(async () =>
        {
            last = await GetInboxEntryAsync(module, messageId);
            return last is not null && condition(last);
        }, timeout);
        return last;
    }

    /// <summary>
    /// Arrange for a duplicate delivery (AC-4): makes an already completed stored event uncompleted again,
    /// so the same message id is delivered a second time.
    /// </summary>
    public Task MarkOutboxMessageUncompletedAsync(string module, Guid messageId)
        => WithContextAsync(module, async db =>
        {
            var row = Enumerate(GetSetProperty(db, "Outbox")).Single(r => Get<Guid>(r, "Id") == messageId);
            db.Entry(row).Property("SentAt").CurrentValue = null;
            await db.SaveChangesAsync();
            return 0;
        });

    // ---------------------------------------------------------------------------------------------
    // ManagementGroups — user copy ReadModel<UserData>, groups and members
    // ---------------------------------------------------------------------------------------------

    /// <summary>Seeds the ManagementGroups user copy through its <c>Upsert(UserSignedUp)</c> factory.</summary>
    public Task SeedUserCopyAsync(Guid userId, string email)
        => WithContextAsync(ManagementGroups, async db =>
        {
            var normalized = email.ToLowerInvariant();
            var signedUp = new UserSignedUp(userId, normalized) { Version = 1, Data = new UserData(normalized) };
            db.Add(InvokeUpsert(ReadModelClrType(db, typeof(UserData)), signedUp));
            await db.SaveChangesAsync();
            return 0;
        });

    public Task<IReadOnlyList<ReadModelRow<UserData>>> GetUserCopiesAsync()
        => WithContextAsync(ManagementGroups, db => Task.FromResult(ReadAll<UserData>(db)));

    public async Task<ReadModelRow<UserData>?> GetUserCopyAsync(Guid userId)
        => (await GetUserCopiesAsync()).SingleOrDefault(c => c.Id == userId);

    public async Task<IReadOnlyList<ReadModelRow<UserData>>> GetUserCopiesByEmailAsync(string email)
        => (await GetUserCopiesAsync())
            .Where(c => string.Equals(c.Data?.Email, email, StringComparison.OrdinalIgnoreCase))
            .ToList();

    /// <summary>
    /// Seeds a ManagementGroups group and its member rows through the domain factories
    /// <c>ManagementGroup.Create(CreateManagementGroupCommand, DateTime)</c> and
    /// <c>GroupMember.Create(AddGroupMemberCommand, Guid, DateTime)</c> (generated/core-surface.json).
    /// The owner is not a member row (F-10).
    /// </summary>
    public Task<SeededManagementGroup> SeedManagementGroupAsync(Guid ownerId, string name, params (Guid UserId, string Email)[] members)
        => WithContextAsync(ManagementGroups, async db =>
        {
            var now = DateTime.UtcNow;
            var groupType = EntityClrType(db, "ManagementGroup");
            var memberType = EntityClrType(db, "GroupMember");

            var groupId = Guid.CreateVersion7();
            var createGroup = FactoryMethod(groupType, "Create", 2);
            var groupCommand = BuildCommand(createGroup.GetParameters()[0].ParameterType, new Dictionary<string, object?>
            {
                ["id"] = groupId,
                ["groupid"] = groupId,
                ["name"] = name,
                ["description"] = null,
                ["ownerid"] = ownerId,
                ["userid"] = ownerId,
                ["requesterid"] = ownerId,
            });
            var group = createGroup.Invoke(null, new[] { groupCommand, (object)now })!;
            db.Add(group);
            EnsureValue(db, group, "OwnerId", ownerId);
            groupId = (Guid)db.Entry(group).Property("Id").CurrentValue!;

            var createMember = FactoryMethod(memberType, "Create", 3);
            foreach (var (userId, email) in members)
            {
                var memberCommand = BuildCommand(createMember.GetParameters()[0].ParameterType, new Dictionary<string, object?>
                {
                    ["groupid"] = groupId,
                    ["id"] = groupId,
                    ["email"] = email.ToLowerInvariant(),
                    ["ownerid"] = ownerId,
                    ["requesterid"] = ownerId,
                    ["userid"] = ownerId,
                });
                var member = createMember.Invoke(null, new[] { memberCommand, (object)userId, now })!;
                EnsureMemberKey(member, groupId, userId);
                db.Add(member);
            }

            await db.SaveChangesAsync();

            var version = Convert.ToInt64(db.Entry(group).Property("Version").CurrentValue);
            return new SeededManagementGroup(groupId, ownerId, version, members.Select(m => m.UserId).ToList());
        });

    /// <summary>Current version of a ManagementGroups group, also when the group is soft-deleted (FR-008).</summary>
    public Task<long> GetManagementGroupVersionAsync(Guid groupId)
        => WithContextAsync(ManagementGroups, db =>
        {
            var groups = (IQueryable<object>)SetOf(db, EntityClrType(db, "ManagementGroup"));
            var group = Enumerate(groups.IgnoreQueryFilters())
                .Single(g => Get<Guid>(g, "Id") == groupId);
            return Task.FromResult(Convert.ToInt64(GetRequired(group, "Version")));
        });

    /// <summary>User ids of the member rows of a ManagementGroups group.</summary>
    public Task<IReadOnlyList<Guid>> GetManagementGroupMemberIdsAsync(Guid groupId)
        => WithContextAsync(ManagementGroups, db =>
        {
            IReadOnlyList<Guid> ids = Enumerate(SetOf(db, EntityClrType(db, "GroupMember")))
                .Where(m => Get<Guid>(m, "GroupId") == groupId)
                .Select(m => Get<Guid>(m, "UserId"))
                .ToList();
            return Task.FromResult(ids);
        });

    // ---------------------------------------------------------------------------------------------
    // Resources — group copy ReadModel<GroupState>
    // ---------------------------------------------------------------------------------------------

    /// <summary>Seeds the Resources group copy through its <c>Upsert(IReadModelEvent&lt;GroupState&gt;)</c> factory.</summary>
    public Task SeedGroupCopyAsync(Guid groupId, long version, GroupState state)
        => WithContextAsync(Resources, async db =>
        {
            var created = new GroupCreated(groupId, state.OwnerId) { Version = version, Data = state };
            db.Add(InvokeUpsert(ReadModelClrType(db, typeof(GroupState)), created));
            await db.SaveChangesAsync();
            return 0;
        });

    public Task<ReadModelRow<GroupState>?> GetGroupCopyAsync(Guid groupId)
        => WithContextAsync(Resources, db =>
            Task.FromResult(ReadAll<GroupState>(db).SingleOrDefault(c => c.Id == groupId)));

    // ---------------------------------------------------------------------------------------------
    // Raw access for helpers
    // ---------------------------------------------------------------------------------------------

    /// <summary>Runs <paramref name="action"/> with a fresh scoped DbContext of <paramref name="module"/>.</summary>
    public async Task<T> WithContextAsync<T>(string module, Func<DbContext, Task<T>> action)
    {
        using var scope = _services.CreateScope();
        var db = (DbContext)scope.ServiceProvider.GetRequiredService(DbContextType(module));
        return await action(db);
    }

    public static Type DbContextType(string module)
    {
        var name = module + "DbContext";
        var type = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => a.GetName().Name?.StartsWith("ThingsBooksy.Modules.", StringComparison.Ordinal) == true)
            .SelectMany(SafeTypes)
            .FirstOrDefault(t => t.Name == name && typeof(DbContext).IsAssignableFrom(t) && !t.IsAbstract);
        return type ?? throw new InvalidOperationException($"DbContext '{name}' was not found in the loaded module assemblies.");
    }

    internal static string Normalize(string? value)
        => (value ?? string.Empty).Replace("_", string.Empty).Replace("-", string.Empty).ToLowerInvariant();

    private static IEnumerable<Type> SafeTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            return e.Types.Where(t => t is not null)!;
        }
    }

    private static IReadOnlyList<ReadModelRow<TData>> ReadAll<TData>(DbContext db)
    {
        var clr = ReadModelClrType(db, typeof(TData));
        return Enumerate(SetOf(db, clr))
            .Select(r => new ReadModelRow<TData>(
                Get<Guid>(r, "Id"),
                Convert.ToInt64(GetRequired(r, "Version")),
                (TData)GetRequired(r, "Data")!))
            .ToList();
    }

    /// <summary>The entity of <paramref name="db"/> that derives from <c>ReadModel&lt;dataType&gt;</c>.</summary>
    private static Type ReadModelClrType(DbContext db, Type dataType)
    {
        var matches = db.Model.GetEntityTypes()
            .Select(e => e.ClrType)
            .Where(t => DerivesFromReadModelOf(t, dataType))
            .Distinct()
            .ToList();

        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new InvalidOperationException(
                $"{db.GetType().Name} maps no entity deriving from ReadModel<{dataType.Name}> (story 017 FR-007)."),
            _ => throw new InvalidOperationException(
                $"{db.GetType().Name} maps more than one ReadModel<{dataType.Name}>: {string.Join(", ", matches.Select(m => m.FullName))}."),
        };
    }

    private static bool DerivesFromReadModelOf(Type type, Type dataType)
    {
        for (var t = type.BaseType; t is not null; t = t.BaseType)
        {
            if (t.IsGenericType && t.Name == "ReadModel`1" && t.GetGenericArguments()[0] == dataType)
                return true;
        }

        return false;
    }

    private static object InvokeUpsert(Type readModelType, object @event)
    {
        var upsert = readModelType.GetMethods(AnyStatic)
            .FirstOrDefault(m => m.Name == "Upsert"
                && m.GetParameters().Length == 1
                && m.GetParameters()[0].ParameterType.IsInstanceOfType(@event));
        if (upsert is null)
            throw new InvalidOperationException($"{readModelType.FullName} has no static Upsert accepting {@event.GetType().Name}.");
        return upsert.Invoke(null, new[] { @event })!;
    }

    private static void EnsureValue(DbContext db, object entity, string property, object value)
    {
        var entry = db.Entry(entity).Property(property);
        if (!Equals(entry.CurrentValue, value))
            entry.CurrentValue = value;
    }

    /// <summary>
    /// The member row must belong to the seeded group and user; the factory takes them from its
    /// command / argument, this only guards against a command shape the builder could not fill.
    /// </summary>
    private static void EnsureMemberKey(object member, Guid groupId, Guid userId)
    {
        foreach (var (name, value) in new[] { ("GroupId", groupId), ("UserId", userId) })
        {
            var property = member.GetType().GetProperty(name, AnyInstance)
                           ?? throw new InvalidOperationException($"{member.GetType().Name} has no property '{name}'.");
            if (!Equals(property.GetValue(member), value))
                property.SetValue(member, value);
        }
    }

    private static Type EntityClrType(DbContext db, string name)
        => db.Model.GetEntityTypes().Select(e => e.ClrType).FirstOrDefault(t => t.Name == name)
           ?? throw new InvalidOperationException($"{db.GetType().Name} maps no entity named '{name}'.");

    private static MethodInfo FactoryMethod(Type type, string name, int parameterCount)
        => type.GetMethods(AnyStatic).FirstOrDefault(m => m.Name == name && m.GetParameters().Length == parameterCount)
           ?? throw new InvalidOperationException($"{type.FullName} has no static {name} with {parameterCount} parameters.");

    /// <summary>
    /// Builds a command record by constructor parameter / property name (case-insensitive) from
    /// <paramref name="values"/>; parameters without a value get a neutral default.
    /// </summary>
    private static object BuildCommand(Type commandType, IReadOnlyDictionary<string, object?> values)
    {
        var ctor = commandType.GetConstructors(AnyInstance).OrderByDescending(c => c.GetParameters().Length).First();
        var used = new HashSet<string>();
        var args = ctor.GetParameters().Select(p =>
        {
            var key = Normalize(p.Name);
            if (values.TryGetValue(key, out var value) && Fits(value, p.ParameterType))
            {
                used.Add(key);
                return value;
            }

            return DefaultFor(p.ParameterType);
        }).ToArray();

        var command = ctor.Invoke(args);

        foreach (var property in commandType.GetProperties(AnyInstance).Where(p => p.CanWrite))
        {
            var key = Normalize(property.Name);
            if (!used.Contains(key) && values.TryGetValue(key, out var value) && Fits(value, property.PropertyType))
                property.SetValue(command, value);
        }

        return command;
    }

    private static bool Fits(object? value, Type type)
        => value is null ? !type.IsValueType || Nullable.GetUnderlyingType(type) is not null : type.IsInstanceOfType(value)
           || Nullable.GetUnderlyingType(type)?.IsInstanceOfType(value) == true;

    private static object? DefaultFor(Type type)
    {
        if (type == typeof(string))
            return string.Empty;
        if (type.IsValueType)
            return Activator.CreateInstance(type);
        if (type.IsArray)
            return Array.CreateInstance(type.GetElementType()!, 0);
        if (type.IsGenericType && type.GetGenericTypeDefinition() is var g
            && (g == typeof(IEnumerable<>) || g == typeof(IReadOnlyCollection<>) || g == typeof(IReadOnlyList<>)
                || g == typeof(ICollection<>) || g == typeof(IList<>) || g == typeof(List<>)))
            return Activator.CreateInstance(typeof(List<>).MakeGenericType(type.GetGenericArguments()[0]));
        return null;
    }

    private static object GetSetProperty(DbContext db, string name)
        => db.GetType().GetProperty(name, AnyInstance)?.GetValue(db)
           ?? throw new InvalidOperationException($"{db.GetType().Name} has no DbSet '{name}'.");

    private static object SetOf(DbContext db, Type clrType)
        => typeof(DbContext).GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!.MakeGenericMethod(clrType).Invoke(db, null)!;

    private static List<object> Enumerate(object queryable)
        => ((IEnumerable)queryable).Cast<object>().ToList();

    private static object? GetRequired(object entity, string property)
    {
        var info = entity.GetType().GetProperty(property, AnyInstance)
                   ?? throw new InvalidOperationException(
                       $"{entity.GetType().Name} has no property '{property}' (story 017 data-model.md).");
        return info.GetValue(entity);
    }

    private static T Get<T>(object entity, string property) => (T)GetRequired(entity, property)!;

    private static T? GetOptional<T>(object entity, string property) where T : class
        => entity.GetType().GetProperty(property, AnyInstance)?.GetValue(entity) as T;

    private static DateTime? GetDateTime(object entity, string property)
        => GetRequired(entity, property) switch
        {
            null => null,
            DateTime d => d,
            DateTimeOffset o => o.UtcDateTime,
            var other => throw new InvalidOperationException(
                $"{entity.GetType().Name}.{property} has unexpected type {other.GetType().Name}."),
        };
}
