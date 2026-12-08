using M = Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Client.Services;

/// <summary>My Tools on this PC (STUB: the backend lane fills this in).</summary>
public sealed class ClientToolsService(ClientRuntime rt) : ISystemToolsService
{
    private readonly ClientRuntime _rt = rt;
    internal ClientRuntime Runtime => _rt;
    public Task<IReadOnlyList<AdapterDns>> GetDnsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<AdapterDns>>([]);
    public Task<M.OperationResult> SetDnsAsync(DnsProvider provider, CancellationToken ct) => Task.FromResult(new M.OperationResult(0, 0));
    public Task<CoreParkingSnapshot> GetCoreParkingAsync(CancellationToken ct) => Task.FromResult(new CoreParkingSnapshot([], 100, 100, false));
    public Task<M.OperationResult> SetCoreParkingAsync(int minCoresPercent, CancellationToken ct) => Task.FromResult(new M.OperationResult(0, 0));
    public Task<M.OperationResult> RunRepairAsync(RepairKind kind, IProgress<ConsoleLine> output, CancellationToken ct) => Task.FromResult(new M.OperationResult(0, 0));
    public Task<ToolRestorePointResult> CreateRestorePointAsync(CancellationToken ct) => Task.FromResult(new ToolRestorePointResult(false, false, null));
    public Task<IReadOnlyList<HostsEntry>> GetHostsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<HostsEntry>>([]);
    public Task<M.OperationResult> SaveHostsAsync(IReadOnlyList<HostsEntry> entries, CancellationToken ct) => Task.FromResult(new M.OperationResult(0, 0));
    public Task<IReadOnlyList<RegistryIssue>> ScanRegistryAsync(IProgress<M.ScanProgress>? progress, CancellationToken ct) => Task.FromResult<IReadOnlyList<RegistryIssue>>([]);
    public Task<RegistryFixResult> FixRegistryAsync(IReadOnlyCollection<string> issueIds, CancellationToken ct) => Task.FromResult(new RegistryFixResult(0, 0, null));
    public Task<IReadOnlyList<ShadowCopyInfo>> GetShadowCopiesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<ShadowCopyInfo>>([]);
    public Task<M.OperationResult> DeleteOlderShadowCopiesAsync(CancellationToken ct) => Task.FromResult(new M.OperationResult(0, 0));
    public Task<TimerStatus> GetTimerStatusAsync(CancellationToken ct) => Task.FromResult(new TimerStatus(15.625, 0.5, 15.625, false));
    public Task<IReadOnlyList<ExternalTool>> GetExternalToolsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<ExternalTool>>([]);
    public Task<M.OperationResult> LaunchExternalToolAsync(string toolId, CancellationToken ct) => Task.FromResult(new M.OperationResult(0, 0));
}
