using Spruce.Core;
using Spruce.Ipc;

namespace Spruce.Client.Tests;

/// <summary>The shipped system names (pre-1.0 rename). The installer, the workflows and docs/HELPER.md use the same
/// strings; change them together or not at all.</summary>
public sealed class ProductNamesTests
{
    [Fact]
    public void Service_pipe_and_folders_use_the_final_names()
    {
        Assert.Equal("CleanMyWindowsHelper", IpcConstants.ServiceName);
        Assert.Equal("Clean My Windows Helper", IpcConstants.ServiceDisplayName);
        Assert.Equal("CleanMyWindows.Helper.v1", IpcConstants.PipeName);
        Assert.Equal("Clean My Windows", ProductNames.DataFolderName);
        Assert.Equal("CleanMyWindows.exe", ProductNames.AppExe);
        Assert.Equal("CleanMyWindows.Helper.exe", ProductNames.HelperExe);
        Assert.Equal(IpcConstants.ServiceName, HelperAvailability.ServiceName);
        Assert.Equal(IpcConstants.PipeName, new ClientOptions().PipeName);
        Assert.Equal(ProductNames.DataFolderName, Path.GetFileName(new ClientOptions().DataDirectory));
    }

    [Fact]
    public void Installer_registers_the_same_service_and_exe_names()
    {
        var iss = File.ReadAllText(Path.Combine(RepoRoot(), "installer", "CleanMyWindows.iss"));
        Assert.Contains($"#define ServiceName \"{IpcConstants.ServiceName}\"", iss);
        Assert.Contains($"#define AppExe \"{ProductNames.AppExe}\"", iss);
        Assert.Contains($"#define HelperExe \"{ProductNames.HelperExe}\"", iss);
        Assert.Contains(IpcConstants.ServiceDisplayName, iss);
        Assert.Contains(IpcConstants.ServiceDescription, iss);
        Assert.Contains(@"{commonappdata}\" + ProductNames.DataFolderName, iss);
    }

    private static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "installer", "CleanMyWindows.iss"))) return d.FullName;
        throw new InvalidOperationException("repository root not found");
    }
}
