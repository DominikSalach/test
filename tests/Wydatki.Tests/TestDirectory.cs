namespace Wydatki.Tests;

internal sealed class TestDirectory : IDisposable
{
    private readonly string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wydatki-tests-" + Guid.NewGuid().ToString("N"));

    public TestDirectory() => Directory.CreateDirectory(directory);

    public string FilePath(string name) => System.IO.Path.Combine(directory, name);

    public string Write(string name, string content)
    {
        var path = FilePath(name);
        File.WriteAllText(path, content);
        return path;
    }

    public void Dispose() => Directory.Delete(directory, recursive: true);
}
