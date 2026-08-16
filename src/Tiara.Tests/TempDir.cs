namespace Tiara.Tests;

/// <summary>Per-test disposable temp directory (xUnit creates a test-class instance per test).</summary>
public sealed class TempDir : IDisposable
{
    public string Path { get; } =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tiara-tests-" + System.IO.Path.GetRandomFileName());

    public TempDir() => Directory.CreateDirectory(Path);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (Exception)
        {
            // best-effort cleanup of temp files; never fail a test over this
        }
    }
}
