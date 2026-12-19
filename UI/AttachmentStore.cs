using Microsoft.AspNetCore.Components.Forms;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Workbench;

internal sealed record Attachment(string Path)
{
    public string Name => System.IO.Path.GetFileName(Path);
    public string? MediaType => System.IO.Path.GetExtension(Name).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".txt" or ".log" or ".csv" or ".md" => "text/plain",
        _ => null
    };
}

internal sealed class AttachmentStore(int id, Connections source, bool example)
{
    public const long MaxSize = 20 * 1024 * 1024;
    private readonly string folder = Path.Combine(Account.Folder, "attachments", SourceKey(source, example), id.ToString());

    private static string SourceKey(Connections source, bool example)
    {
        if (example) return "Example";
        if (source.Mode == "Sample") return "Sample";
        var identity = $"{source.Mode}\n{source.AcrsServer.Trim()}\n{source.AcrsDatabase.Trim()}".ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }

    public List<Attachment> Read() => Directory.Exists(folder)
        ? Directory.EnumerateDirectories(folder)
            .Where(directory => Guid.TryParseExact(Path.GetFileName(directory), "N", out _))
            .SelectMany(directory => Directory.EnumerateFiles(directory))
            .Where(path => !path.EndsWith(".uploading", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .Select(path => new Attachment(path)).ToList()
        : [];

    public async Task AddAsync(IBrowserFile file)
    {
        var name = file.Name;
        if (name.Length is 0 or > 180 || name != Path.GetFileName(name) ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.EndsWith(' ') || name.EndsWith('.') ||
            name.EndsWith(".uploading", StringComparison.OrdinalIgnoreCase) ||
            Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])(?:\.|$)", RegexOptions.IgnoreCase))
            throw new InvalidDataException("Choose a file with a valid Windows filename.");
        if (file.Size <= 0 || file.Size > MaxSize)
            throw new InvalidDataException($"{name} must be between 1 byte and 20 MB.");

        var directory = Directory.CreateDirectory(Path.Combine(folder, Guid.NewGuid().ToString("N")));
        var temporary = Path.Combine(directory.FullName, ".uploading");
        try
        {
            await using var input = file.OpenReadStream(MaxSize);
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await input.CopyToAsync(output);
            File.Move(temporary, Path.Combine(directory.FullName, name));
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public static void Remove(Attachment file)
    {
        File.Delete(file.Path);
        Directory.Delete(Path.GetDirectoryName(file.Path)!);
    }
}
