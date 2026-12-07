using System.Reflection;
using Spruce.Core.Journal;
using Spruce.Helper;
using Spruce.Ipc;

// Spruce.Helper: LocalSystem service that performs the admin work for the non-elevated Spruce UI.
// Install: docs/HELPER.md. It accepts only catalog ids and fixed operations over \\.\pipe\Spruce.Helper.v1.

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(o => o.ServiceName = HelperPaths.ServiceName);

builder.Services.AddSingleton<FileAuditLog>(sp =>
{
    var log = sp.GetRequiredService<ILogger<FileAuditLog>>();
    foreach (var dir in new[] { HelperPaths.DataRoot, HelperPaths.JournalDir, HelperPaths.HoldingDir, HelperPaths.AuditDir, HelperPaths.TempDir })
        // Everything the helper reads back (journal runs, hold folders, its own audit files) is checked, not only the
        // folders: anything inside that someone else owns or can write is renamed out of the way and never loaded.
        SecureDirectory.Ensure(dir, log, checkContents: dir != HelperPaths.DataRoot && dir != HelperPaths.TempDir);
    return new FileAuditLog(HelperPaths.AuditDir, log);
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
    return new HelperState(HelperState.LoadCatalog(HelperPaths.CatalogRoot, log), new UndoJournal(HelperPaths.JournalDir), version);
});
builder.Services.AddSingleton<ClientVerifier>();
builder.Services.AddHostedService<PipeServerHost>();

builder.Build().Run();
