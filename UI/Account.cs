using System.Text.Json;

namespace Workbench;

public sealed record Account(string Name, string Photo)
{
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EWCR");
    private static string FileName => Path.Combine(Folder, "account.json");
    public static Account Load()
    {
        try
        {
            if (File.Exists(FileName) && JsonSerializer.Deserialize<Account>(File.ReadAllText(FileName)) is { Name: not null, Photo: not null } account)
                return account;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return new(Environment.UserName, "");
    }

    public void Save() => SaveFile(FileName, this);

    internal static void SaveFile<T>(string path, T value, string? folder = null)
    {
        Directory.CreateDirectory(folder ?? Folder);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(value));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    public string Initials => string.Concat(Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(word=>char.ToUpperInvariant(word[0])));
}
