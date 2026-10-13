using System;
using System.Threading;
using System.Threading.Tasks;
using Humanizer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ThingsBooksy.Shared.Abstractions.Commands;

namespace ThingsBooksy.Shared.Infrastructure.Postgres.Decorators;

[Decorator]
public class TransactionalCommandHandlerDecorator<T> : ICommandHandler<T> where T : class, ICommand
{
    private readonly ICommandHandler<T> _handler;
    private readonly UnitOfWorkTypeRegistry _unitOfWorkTypeRegistry;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<TransactionalCommandHandlerDecorator<T>> _logger;

    public TransactionalCommandHandlerDecorator(ICommandHandler<T> handler, UnitOfWorkTypeRegistry unitOfWorkTypeRegistry,
        IServiceProvider serviceProvider, ILogger<TransactionalCommandHandlerDecorator<T>> logger)
    {
        _handler = handler;
        _unitOfWorkTypeRegistry = unitOfWorkTypeRegistry;
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    public async Task HandleAsync(T command, CancellationToken cancellationToken = default)
    {
        var unitOfWorkType = _unitOfWorkTypeRegistry.Resolve<T>();
        if (unitOfWorkType is null)
        {
            await _handler.HandleAsync(command, cancellationToken);
            return;
        }

        var unitOfWork = (IUnitOfWork)_serviceProvider.GetRequiredService(unitOfWorkType);
        _serviceProvider.GetRequiredService<UnitOfWorkScope>().Module = typeof(T).GetModuleName();
        var unitOfWorkName = unitOfWorkType.Name;
        var name = command.GetType().Name.Underscore();
        _logger.LogInformation("Handling: {Name} using TX ({UnitOfWorkName})...", name, unitOfWorkName);
        await unitOfWork.ExecuteAsync(() => _handler.HandleAsync(command, cancellationToken));
        _logger.LogInformation("Handled: {Name} using TX ({UnitOfWorkName})", name, unitOfWorkName);
    }
}

/// <summary>
/// Runs a command handler that returns a value inside the unit of work of the command's module
/// (story 017, FR-001), like <see cref="TransactionalCommandHandlerDecorator{T}"/>.
/// </summary>
[Decorator]
public class TransactionalCommandHandlerDecorator<T, TResult> : ICommandHandler<T, TResult> where T : class, ICommand
{
    private readonly ICommandHandler<T, TResult> _handler;
    private readonly UnitOfWorkTypeRegistry _unitOfWorkTypeRegistry;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<TransactionalCommandHandlerDecorator<T, TResult>> _logger;

    public TransactionalCommandHandlerDecorator(ICommandHandler<T, TResult> handler, UnitOfWorkTypeRegistry unitOfWorkTypeRegistry,
        IServiceProvider serviceProvider, ILogger<TransactionalCommandHandlerDecorator<T, TResult>> logger)
    {
        _handler = handler;
        _unitOfWorkTypeRegistry = unitOfWorkTypeRegistry;
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    public async Task<TResult> HandleAsync(T command, CancellationToken cancellationToken = default)
    {
        var unitOfWorkType = _unitOfWorkTypeRegistry.Resolve<T>();
        if (unitOfWorkType is null)
        {
            return await _handler.HandleAsync(command, cancellationToken);
        }

        var unitOfWork = (IUnitOfWork)_serviceProvider.GetRequiredService(unitOfWorkType);
        _serviceProvider.GetRequiredService<UnitOfWorkScope>().Module = typeof(T).GetModuleName();
        var unitOfWorkName = unitOfWorkType.Name;
        var name = command.GetType().Name.Underscore();
        _logger.LogInformation("Handling: {Name} using TX ({UnitOfWorkName})...", name, unitOfWorkName);
        TResult result = default!;
        await unitOfWork.ExecuteAsync(async () => result = await _handler.HandleAsync(command, cancellationToken));
        _logger.LogInformation("Handled: {Name} using TX ({UnitOfWorkName})", name, unitOfWorkName);
        return result;
    }
}
