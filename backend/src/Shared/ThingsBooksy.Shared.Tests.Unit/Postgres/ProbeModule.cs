using ThingsBooksy.Shared.Abstractions.Commands;
using ThingsBooksy.Shared.Infrastructure.Postgres;

// Module-shaped namespace (ThingsBooksy.Modules.{Module}.…), so the module name resolves to "probe"
// exactly as it does for a real module's commands and unit of work.
namespace ThingsBooksy.Modules.Probe.Core;

internal sealed record ProbeObservation(bool InsideUnitOfWork, string? Module);

internal sealed class ProbeUnitOfWork : IUnitOfWork
{
    private readonly UnitOfWorkScope _scope;

    public ProbeUnitOfWork(UnitOfWorkScope scope) => _scope = scope;

    public bool InsideUnitOfWork { get; private set; }
    public int Executions { get; private set; }
    public ProbeObservation? Observed { get; private set; }

    public async Task ExecuteAsync(Func<Task> action)
    {
        Executions++;
        InsideUnitOfWork = true;
        try
        {
            await action();
        }
        finally
        {
            InsideUnitOfWork = false;
        }
    }

    public void Observe() => Observed = new ProbeObservation(InsideUnitOfWork, _scope.Module);
}

internal sealed record ProbeCommand : ICommand;

internal sealed record ProbeCommandWithResult : ICommand;

internal sealed class ProbeCommandHandler : ICommandHandler<ProbeCommand>
{
    private readonly ProbeUnitOfWork _unitOfWork;

    public ProbeCommandHandler(ProbeUnitOfWork unitOfWork) => _unitOfWork = unitOfWork;

    public Task HandleAsync(ProbeCommand command, CancellationToken cancellationToken = default)
    {
        _unitOfWork.Observe();
        return Task.CompletedTask;
    }
}

internal sealed class ProbeCommandWithResultHandler : ICommandHandler<ProbeCommandWithResult, Guid>
{
    public static readonly Guid Result = Guid.CreateVersion7();

    private readonly ProbeUnitOfWork _unitOfWork;

    public ProbeCommandWithResultHandler(ProbeUnitOfWork unitOfWork) => _unitOfWork = unitOfWork;

    public Task<Guid> HandleAsync(ProbeCommandWithResult command, CancellationToken cancellationToken = default)
    {
        _unitOfWork.Observe();
        return Task.FromResult(Result);
    }
}
