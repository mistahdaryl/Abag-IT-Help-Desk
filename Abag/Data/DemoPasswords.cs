using System.Text.Json;

namespace Abag.Data;

// Shared by the disposable in-memory demo and its loopback Playwright runner.
internal static class DemoPasswords
{
    public static async Task<Dictionary<string, string>> LoadLocalAsync()
    {
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Abag", "demo-roles.json");
        if (!File.Exists(file)) return new();
        return JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(file)) ?? new();
    }
}
