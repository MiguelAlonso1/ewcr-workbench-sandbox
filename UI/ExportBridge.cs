namespace Workbench;

public interface IExportBridge
{
    Task<bool> OpenAsync(string path) => Task.FromResult(false);
    Task<bool> SaveAsync(string fileName, byte[] content);
}

