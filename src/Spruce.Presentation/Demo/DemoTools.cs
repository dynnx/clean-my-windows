using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.Demo;

/// <summary>My Tools in --demo mode (STUB: the backend lane fills this in with believable demo data).</summary>
public sealed class DemoToolsService(DemoTiming t, IHistoryService history) : ISystemToolsService
{
    private readonly DemoTiming _t = t;
    private readonly IHistoryService _history = history;
    public Task<IReadOnlyList<AdapterDns>> GetDnsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<AdapterDns>>([]);
    public Task<OperationResult> SetDnsAsync(DnsProvider provider, CancellationToken ct) => Task.FromResult(new OperationResult(0, 0));
    public Task<CoreParkingSnapshot> GetCoreParkingAsync(CancellationToken ct) => Task.FromResult(new CoreParkingSnapshot([], 100, 100, false));
    public Task<OperationResult> SetCoreParkingAsync(int minCoresPercent, CancellationToken ct) => Task.FromResult(new OperationResult(0, 0));
    public Task<OperationResult> RunRepairAsync(RepairKind kind, IProgress<ConsoleLine> output, CancellationToken ct) => Task.FromResult(new OperationResult(0, 0));
    public Task<ToolRestorePointResult> CreateRestorePointAsync(CancellationToken ct) => Task.FromResult(new ToolRestorePointResult(false, false, null));
    public Task<IReadOnlyList<HostsEntry>> GetHostsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<HostsEntry>>([]);
    public Task<OperationResult> SaveHostsAsync(IReadOnlyList<HostsEntry> entries, CancellationToken ct) => Task.FromResult(new OperationResult(0, 0));
    public Task<IReadOnlyList<RegistryIssue>> ScanRegistryAsync(IProgress<ScanProgress>? progress, CancellationToken ct) => Task.FromResult<IReadOnlyList<RegistryIssue>>([]);
    public Task<RegistryFixResult> FixRegistryAsync(IReadOnlyCollection<string> issueIds, CancellationToken ct) => Task.FromResult(new RegistryFixResult(0, 0, null));
    public Task<IReadOnlyList<ShadowCopyInfo>> GetShadowCopiesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<ShadowCopyInfo>>([]);
    public Task<OperationResult> DeleteOlderShadowCopiesAsync(CancellationToken ct) => Task.FromResult(new OperationResult(0, 0));
    public Task<TimerStatus> GetTimerStatusAsync(CancellationToken ct) => Task.FromResult(new TimerStatus(15.625, 0.5, 15.625, false));
    public Task<IReadOnlyList<ExternalTool>> GetExternalToolsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<ExternalTool>>([]);
    public Task<OperationResult> LaunchExternalToolAsync(string toolId, CancellationToken ct) => Task.FromResult(new OperationResult(0, 0));
}
