using Xunit;

namespace NOVA.Windows.Tests;

public sealed class WindowsApplicationCatalogTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Resolves_approved_aliases_with_normalization()
    {
        var system = _temp.CreateDirectory("system");
        var windows = _temp.CreateDirectory("windows");
        _temp.CreateFile(Path.Combine("system", "notepad.exe"));
        _temp.CreateFile(Path.Combine("system", "calc.exe"));
        _temp.CreateFile(Path.Combine("windows", "explorer.exe"));
        var catalog = new WindowsApplicationCatalog(system, windows);

        var notepad = catalog.Resolve("  NotePad ");
        var calculator = catalog.Resolve("calc");
        var explorer = catalog.Resolve("File   Explorer");

        Assert.True(notepad.IsResolved);
        Assert.Equal("notepad", notepad.ApplicationId);
        Assert.Equal(Path.Combine(system, "notepad.exe"), notepad.ExecutablePath);
        Assert.Equal("calculator", calculator.ApplicationId);
        Assert.Equal(Path.Combine(system, "calc.exe"), calculator.ExecutablePath);
        Assert.Equal("explorer", explorer.ApplicationId);
        Assert.Equal(Path.Combine(windows, "explorer.exe"), explorer.ExecutablePath);
    }

    [Fact]
    public void Unknown_and_unsafe_identifiers_are_rejected()
    {
        var system = _temp.CreateDirectory("system");
        var catalog = new WindowsApplicationCatalog(system, system);

        var unknown = catalog.Resolve("powershell");
        var arguments = catalog.Resolve("notepad /c calc");
        var path = catalog.Resolve(@"C:\Windows\System32\notepad.exe");
        var blank = catalog.Resolve(" ");
        var control = catalog.Resolve("notepad\u0000");
        var tooLong = catalog.Resolve(new string('a', 101));

        Assert.False(unknown.IsResolved);
        Assert.Equal("not_found", unknown.ErrorCode);
        Assert.False(arguments.IsResolved);
        Assert.Equal("invalid_request", arguments.ErrorCode);
        Assert.Equal("invalid_request", path.ErrorCode);
        Assert.Equal("invalid_request", blank.ErrorCode);
        Assert.Equal("invalid_request", control.ErrorCode);
        Assert.Equal("invalid_request", tooLong.ErrorCode);
    }

    [Fact]
    public void Missing_executable_and_missing_location_are_reported_as_not_found()
    {
        var system = _temp.CreateDirectory("system");
        var present = new WindowsApplicationCatalog(system, system);
        var missing = present.Resolve("notepad");
        var noLocation = new WindowsApplicationCatalog(string.Empty, string.Empty).Resolve("notepad");

        Assert.False(missing.IsResolved);
        Assert.Equal("not_found", missing.ErrorCode);
        Assert.False(noLocation.IsResolved);
        Assert.Equal("not_found", noLocation.ErrorCode);
    }

    [Fact]
    public void Null_input_is_rejected()
    {
        var catalog = new WindowsApplicationCatalog();
        var result = catalog.Resolve(null);

        Assert.False(result.IsResolved);
        Assert.Equal("invalid_request", result.ErrorCode);
    }
}
