using System.Text.Json;

namespace Tars.Application.Common;

public static class DocumentHelper
{
    public static readonly string[] AllowedExtensions = [".pdf", ".docx", ".md", ".txt"];

    public static List<int> ParseImageIds(string? imageIdsJson)
    {
        if (string.IsNullOrWhiteSpace(imageIdsJson)) return [];
        try
        {
            var list = JsonSerializer.Deserialize<List<int>>(imageIdsJson);
            return list?.Where(id => id > 0).Distinct().ToList() ?? [];
        }
        catch { return []; }
    }

    public static string ContentTypeFor(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".md" => "text/markdown",
        _ => "text/plain"
    };
}
