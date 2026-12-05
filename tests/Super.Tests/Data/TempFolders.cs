namespace Super.Tests;

/// <summary>Fresh folders under the system temp folder, each deleted with the test class that asked for it.</summary>
public abstract class TempFolders : IDisposable
{
    private readonly List<string> _folders = [];

    public void Dispose()
    {
        _folders.ForEach(folder => Directory.Delete(folder, recursive: true));
        GC.SuppressFinalize(this);
    }

    protected string Temp()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        _folders.Add(folder);
        return folder;
    }
}
