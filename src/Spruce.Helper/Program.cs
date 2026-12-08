using System.Reflection;
using Spruce.Core.Journal;
using Spruce.Helper;
using Spruce.Ipc;

// Spruce.Helper: LocalSystem service that performs the admin work for the non-elevated Spruce UI.
// Install: docs/HELPER.md. It accepts only catalog ids and fixed operations over \\.\pipe\CleanMyWindows.Helper.v1.

// Uninstaller only: "Undo all changes Clean My Windows made" and what happens to held files (UndoAllCommand). Never
// reached when the service manager starts the helper (it passes no arguments).
if (UndoAllCommand.Requested(args)) return await UndoAllCommand.RunAsync(args);

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(o => o.ServiceName = HelperPaths.ServiceName);
// Its own rolling file (%ProgramData%\Clean My Windows\logs\helper.log, Information and up, five backups) beside the
// Event Log. It starts writing once the folder is secured below; earlier lines wait in a short buffer.
builder.Logging.AddProvider(FileLoggerProvider.Instance);
builder.Logging.AddFilter<FileLoggerProvider>(null, LogLevel.Information);

builder.Services.AddSingleton<FileAuditLog>(sp =>
{
    var log = sp.GetRequiredService<ILogger<FileAuditLog>>();
    foreach (var dir in new[] { HelperPaths.DataRoot, HelperPaths.JournalDir, HelperPaths.HoldingDir, HelperPaths.AuditDir, HelperPaths.LogsDir, HelperPaths.TempDir, HelperPaths.BackupsDir })
        // Everything the helper reads back (journal runs, hold folders, its own audit files) is checked, not only the
        // folders: anything inside that someone else owns or can write is renamed out of the way and never loaded.
        SecureDirectory.Ensure(dir, log, checkContents: dir != HelperPaths.DataRoot && dir != HelperPaths.TempDir);
    FileLoggerProvider.Instance.Enable(HelperPaths.LogsDir);
    var audit = new FileAuditLog(HelperPaths.AuditDir, log);
    HelperOperations.HelperLogPath = FileLoggerProvider.Instance.FilePath;
    HelperOperations.AuditLogPath = audit.FilePath;
    return audit;
});
builder.Services.AddSingleton<IHelperAuditLog>(sp => sp.GetRequiredService<FileAuditLog>());
builder.Services.AddSingleton(sp => new HelperServerContext(sp.GetRequiredService<IHelperAuditLog>()));
builder.Services.AddSingleton(sp =>
{
    sp.GetRequiredService<FileAuditLog>(); // data folders secured before the journal opens
    var log = sp.GetRequiredService<ILogger<HelperState>>();
    var version = typeof(HelperState).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
    if (SecureDirectory.IsUserWritable(HelperPaths.InstallRoot))
    {
#if DEBUG
        log.LogWarning("Install folder {Root} is writable by ordinary users. Acceptable only on a dev machine.", HelperPaths.InstallRoot);
#else
        throw new InvalidOperationException($"Install folder {HelperPaths.InstallRoot} is writable by ordinary users. Reinstall Clean My Windows under Program Files.");
#endif
    }
    // The folders above it count too: whoever can rename one of them can swap the whole install folder for their own.
    if (SecureDirectory.ReplaceableAncestor(HelperPaths.InstallRoot) is { } weak)
    {
#if DEBUG
        log.LogWarning("{Folder}, above the install folder, can be renamed or replaced by ordinary users. Acceptable only on a dev machine.", weak);
#else
        throw new InvalidOperationException($"{weak}, above the install folder, can be renamed or replaced by ordinary users. Reinstall Clean My Windows under Program Files.");
#endif
    }
    var journal = new UndoJournal(HelperPaths.JournalDir);
    // Runs a crash, a killed service or a power loss cut short have no end record: mark them interrupted, so listRuns
    // flags them and the UI offers Undo (polish plan 0.8). Nothing is running yet at this point.
    var interrupted = journal.MarkInterruptedRuns();
    if (interrupted.Count > 0) log.LogWarning("{Count} tweak runs were cut short before they finished: {Runs}", interrupted.Count, string.Join(", ", interrupted));
    var catalogHash = CatalogHash.TryCompute(HelperPaths.CatalogRoot);
    log.LogInformation("Clean My Windows Helper {Version} starting: protocol {Protocol}, catalog {Hash}, {Os}, {Arch}",
        version, IpcConstants.ProtocolVersion, catalogHash ?? "(none)", Environment.OSVersion.VersionString,
        System.Runtime.InteropServices.RuntimeInformation.OSArchitecture);
    return new HelperState(HelperState.LoadCatalog(HelperPaths.CatalogRoot, log), journal, version) { CatalogHash = catalogHash };
});
builder.Services.AddSingleton<ClientVerifier>();
builder.Services.AddHostedService<HoldPurgeService>(); // expired holds go at start and daily, not only at the next clean
builder.Services.AddHostedService<PipeServerHost>();

await builder.Build().RunAsync();
return 0;
