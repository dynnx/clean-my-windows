using Spruce.Core.Cleanup;
using Spruce.Core.Tests.Fakes;

namespace Spruce.Core.Tests;

/// <summary>Polish plan 0.1: what the user may send to the Recycle Bin from Space Lens, My Clutter and app leftovers.</summary>
public sealed class UserDeleteGuardTests
{
    private readonly FakeFileSystem _fs = new();

    private UserDeleteGuard Guard(IEnumerable<string>? known = null, IEnumerable<string>? own = null) => new(_fs, known, own);

    [Theory]
    // drive roots, shares, junk input
    [InlineData(@"C:\")]
    [InlineData(@"D:\")]
    [InlineData(@"\\server\share\folder")]
    [InlineData(@"relative\path")]
    [InlineData(@"C:\Users\bob\Videos\*other")]
    // Windows and below
    [InlineData(@"C:\Windows")]
    [InlineData(@"C:\Windows\System32")]
    [InlineData(@"C:\Windows\Temp\x.log")]
    // Program Files, Program Files (x86), ProgramData: roots, app folders, contents
    [InlineData(@"C:\Program Files")]
    [InlineData(@"C:\Program Files\Contoso")]
    [InlineData(@"C:\Program Files\Contoso\cache\big.bin")]
    [InlineData(@"C:\Program Files (x86)")]
    [InlineData(@"C:\Program Files (x86)\Steam")]
    [InlineData(@"C:\ProgramData")]
    [InlineData(@"C:\ProgramData\Microsoft")]
    // Users root and profiles
    [InlineData(@"C:\Users")]
    [InlineData(@"C:\Users\bob")]
    [InlineData(@"C:\Users\Public")]
    [InlineData(@"C:\Users\alice")]                         // an account not in the profile list
    [InlineData(@"C:\Users\bob\NTUSER.DAT")]
    // AppData and its roots, in this and other profiles
    [InlineData(@"C:\Users\bob\AppData")]
    [InlineData(@"C:\Users\bob\AppData\Local")]
    [InlineData(@"C:\Users\bob\AppData\LocalLow")]
    [InlineData(@"C:\Users\bob\AppData\Roaming")]
    [InlineData(@"C:\Users\alice\AppData\Roaming")]
    // Known Folder roots
    [InlineData(@"C:\Users\bob\Desktop")]
    [InlineData(@"C:\Users\bob\Documents")]
    [InlineData(@"C:\Users\bob\Downloads")]
    [InlineData(@"C:\Users\bob\Pictures")]
    [InlineData(@"C:\Users\bob\Music")]
    [InlineData(@"C:\Users\bob\Videos")]
    [InlineData(@"C:\Users\bob\OneDrive")]
    [InlineData(@"C:\Users\bob\OneDrive - Contoso")]
    [InlineData(@"C:\Users\alice\Documents")]
    // keys, passwords, mail
    [InlineData(@"C:\Users\bob\AppData\Roaming\Microsoft\Protect")]
    [InlineData(@"C:\Users\bob\AppData\Local\Microsoft\Outlook\mail.ost")]
    // Clean My Windows' own data
    [InlineData(@"C:\Users\bob\AppData\Local\Clean My Windows")]
    [InlineData(@"C:\Users\bob\AppData\Local\Clean My Windows\Holding\x")]
    // system folders and files on any drive
    [InlineData(@"C:\System Volume Information")]
    [InlineData(@"D:\System Volume Information\x")]
    [InlineData(@"C:\$Recycle.Bin")]
    [InlineData(@"D:\$RECYCLE.BIN\S-1-5-21\x")]
    [InlineData(@"C:\pagefile.sys")]
    [InlineData(@"C:\hiberfil.sys")]
    [InlineData(@"C:\swapfile.sys")]
    [InlineData(@"D:\pagefile.sys")]
    public void Refuses(string path) => Assert.NotNull(Guard().Refusal(path));

    [Theory]
    [InlineData(@"C:\Users\bob\Documents\Old projects")]
    [InlineData(@"C:\Users\bob\Documents\thesis-draft.docx")]
    [InlineData(@"C:\Users\bob\Downloads\setup.exe")]
    [InlineData(@"C:\Users\bob\Downloads\Unpacked")]
    [InlineData(@"C:\Users\bob\Videos\big.mkv")]
    [InlineData(@"C:\Users\bob\Pictures\2019")]
    [InlineData(@"C:\Users\bob\OneDrive\Archive")]
    [InlineData(@"C:\Users\bob\AppData\Local\SomeApp\cache.bin")]
    [InlineData(@"C:\Users\bob\AppData\Local\SomeApp")]
    [InlineData(@"C:\Users\bob\source\repos\old")]
    [InlineData(@"D:\Games\Old game")]
    [InlineData(@"D:\Backups\2020.zip")]
    public void Allows(string path) => Assert.Null(Guard().Refusal(path));

    [Theory]
    [InlineData(@"C:\Users\bob\AppData\Roaming\Microsoft")]       // holds Protect, Credentials, Crypto
    [InlineData(@"C:\Users\bob\AppData\Local\Microsoft")]         // holds Outlook, Vault
    public void Refuses_a_folder_that_holds_a_protected_one(string path)
    {
        var why = Guard().Refusal(path);
        Assert.NotNull(why);
        Assert.StartsWith("It contains", why);
    }

    [Fact]
    public void Redirected_known_folders_and_their_ancestors_are_refused_but_their_contents_are_not()
    {
        var g = Guard(known: [@"D:\Data\Documents", @"E:\OneDrive - Contoso"]);
        Assert.NotNull(g.Refusal(@"D:\Data\Documents"));
        Assert.NotNull(g.Refusal(@"D:\Data"));                     // contains Documents
        Assert.NotNull(g.Refusal(@"E:\OneDrive - Contoso"));
        Assert.Null(g.Refusal(@"D:\Data\Documents\report.pdf"));
        Assert.Null(g.Refusal(@"D:\Data\Other"));
        Assert.Null(g.Refusal(@"E:\OneDrive - Contoso\Old"));
    }

    [Fact]
    public void OneDrive_roots_from_the_environment_are_refused()
    {
        _fs.Env["OneDriveCommercial"] = @"D:\OneDrive - Fabrikam";
        Assert.NotNull(Guard().Refusal(@"D:\OneDrive - Fabrikam"));
        Assert.Null(Guard().Refusal(@"D:\OneDrive - Fabrikam\old.zip"));
    }

    [Fact]
    public void Moved_profiles_are_protected_like_ones_under_Users()
    {
        _fs.Profiles.Add(@"D:\Profiles\carol");
        var g = Guard();
        Assert.NotNull(g.Refusal(@"D:\Profiles"));
        Assert.NotNull(g.Refusal(@"D:\Profiles\carol"));
        Assert.NotNull(g.Refusal(@"D:\Profiles\carol\AppData\Local"));
        Assert.NotNull(g.Refusal(@"D:\Profiles\carol\Documents"));
        Assert.Null(g.Refusal(@"D:\Profiles\carol\Documents\notes.txt"));
    }

    [Fact]
    public void Windows_and_Program_Files_follow_the_environment()
    {
        _fs.Env["WINDIR"] = @"D:\Win";
        _fs.Env["SystemRoot"] = @"D:\Win";
        _fs.Env["ProgramFiles"] = @"E:\Apps";
        var g = Guard();
        Assert.NotNull(g.Refusal(@"D:\Win\Logs"));
        Assert.NotNull(g.Refusal(@"E:\Apps\Contoso"));
        Assert.NotNull(g.Refusal(@"E:\Apps"));
    }

    [Fact]
    public void The_apps_own_folders_and_what_holds_them_are_refused()
    {
        var g = Guard(own: [@"D:\Tools\CleanMyWindows"]);
        Assert.NotNull(g.Refusal(@"D:\Tools\CleanMyWindows"));
        Assert.NotNull(g.Refusal(@"D:\Tools\CleanMyWindows\catalog\junk"));
        Assert.NotNull(g.Refusal(@"D:\Tools"));
        Assert.Null(g.Refusal(@"D:\Tools\Other"));
    }

    [Fact]
    public void Reasons_are_plain_sentences()
    {
        var g = Guard();
        Assert.Equal("It is a whole drive.", g.Refusal(@"C:\"));
        Assert.Equal("Windows needs it.", g.Refusal(@"C:\Windows\System32"));
        Assert.Contains("Applications", g.Refusal(@"C:\Program Files\Contoso"), StringComparison.Ordinal);
        Assert.Contains("Documents", g.Refusal(@"C:\Users\bob\Documents"), StringComparison.Ordinal);
    }
}
