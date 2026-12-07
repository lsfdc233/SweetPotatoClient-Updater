using System.Drawing;
using System.Drawing.Imaging;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;

namespace SweetPotatoManager.Services;

public static class PlayerService
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(15),
    };

    public static string PlayerName => AppEnvironment.PlayerName().Trim();

    public static void SavePlayerName(string name)
    {
        var value = name.Trim();
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("玩家名不能为空");
        if (value.Length > 32) throw new ArgumentException("玩家名不能超过 32 个字符");
        AppEnvironment.SavePlayerName(value);
    }

    public static async Task<string?> LoadAvatarAsync(string name, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        try
        {
            var safeName = string.Concat(name.Where(char.IsLetterOrDigit));
            if (safeName.Length == 0) safeName = "player";
            var directory = Path.Combine(Path.GetTempPath(), "SweetPotatoClient-Manager-WinUI");
            Directory.CreateDirectory(directory);
            var target = Path.Combine(directory, $"avatar-{safeName}.png");
            if (File.Exists(target)) return target;

            var encoded = Uri.EscapeDataString(name);
            using var profileRequest = new HttpRequestMessage(
                HttpMethod.Get,
                $"https://api.mojang.com/users/profiles/minecraft/{encoded}");
            profileRequest.Headers.UserAgent.ParseAdd("SweetPotatoClient-Manager-WinUI/0.2");
            using var profileResponse = await Http.SendAsync(profileRequest, cancellationToken);
            if (!profileResponse.IsSuccessStatusCode) return null;

            using var profileJson = JsonDocument.Parse(
                await profileResponse.Content.ReadAsStringAsync(cancellationToken));
            if (!profileJson.RootElement.TryGetProperty("id", out var idNode)) return null;
            var uuid = idNode.GetString();
            if (string.IsNullOrWhiteSpace(uuid)) return null;

            using var sessionResponse = await Http.GetAsync(
                $"https://sessionserver.mojang.com/session/minecraft/profile/{uuid}", cancellationToken);
            if (!sessionResponse.IsSuccessStatusCode) return null;
            using var sessionJson = JsonDocument.Parse(
                await sessionResponse.Content.ReadAsStringAsync(cancellationToken));
            if (!sessionJson.RootElement.TryGetProperty("properties", out var properties) ||
                properties.GetArrayLength() == 0)
            {
                return null;
            }

            var textureValue = properties[0].GetProperty("value").GetString();
            if (string.IsNullOrWhiteSpace(textureValue)) return null;
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(textureValue));
            using var textureJson = JsonDocument.Parse(decoded);
            if (!textureJson.RootElement.TryGetProperty("textures", out var textures) ||
                !textures.TryGetProperty("SKIN", out var skin) ||
                !skin.TryGetProperty("url", out var skinUrlNode))
            {
                return null;
            }

            var skinUrl = skinUrlNode.GetString();
            if (string.IsNullOrWhiteSpace(skinUrl)) return null;
            var bytes = await Http.GetByteArrayAsync(skinUrl, cancellationToken);
            CropHead(bytes, target);
            return File.Exists(target) ? target : null;
        }
        catch
        {
            return null;
        }
    }

    private static void CropHead(byte[] skinBytes, string target)
    {
        using var input = new MemoryStream(skinBytes);
        using var source = Drawing.Image.FromStream(input);
        using var bitmap = new Drawing.Bitmap(128, 128, PixelFormat.Format32bppArgb);
        using (var graphics = Drawing.Graphics.FromImage(bitmap))
        {
            graphics.InterpolationMode = Drawing2D.InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = Drawing2D.PixelOffsetMode.Half;
            graphics.DrawImage(source, new Drawing.Rectangle(0, 0, 128, 128),
                new Drawing.Rectangle(8, 8, 8, 8), Drawing.GraphicsUnit.Pixel);
            if (source.Width >= 48 && source.Height >= 16)
            {
                graphics.DrawImage(source, new Drawing.Rectangle(0, 0, 128, 128),
                    new Drawing.Rectangle(40, 8, 8, 8), Drawing.GraphicsUnit.Pixel);
            }
        }
        bitmap.Save(target, ImageFormat.Png);
    }

    public static string? FallbackAvatar()
    {
        try
        {
            var asset = Path.Combine(AppContext.BaseDirectory, "Assets", "steve.png");
            return File.Exists(asset) ? asset : null;
        }
        catch
        {
            return null;
        }
    }
}
