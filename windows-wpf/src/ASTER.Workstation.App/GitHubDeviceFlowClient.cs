using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ASTER.Workstation.App;

internal sealed record GitHubDeviceAuthorization(string DeviceCode, string UserCode, string VerificationUri, int ExpiresIn, int Interval);

internal static class GitHubDeviceFlowClient
{
    private const string ClientId = "Iv23lipExiGKKpH2O1Dh";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly string TokenPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ASTER", "GitHub", "token.dat");

    public static async Task<GitHubDeviceAuthorization> BeginAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://github.com/login/device/code")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["client_id"] = ClientId, ["scope"] = "offline_access" })
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var response = await Http.SendAsync(request, cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        return new GitHubDeviceAuthorization(root.GetProperty("device_code").GetString()!, root.GetProperty("user_code").GetString()!,
            root.GetProperty("verification_uri").GetString()!, root.GetProperty("expires_in").GetInt32(), root.GetProperty("interval").GetInt32());
    }

    public static async Task<string> CompleteAsync(GitHubDeviceAuthorization authorization, Action<string> status, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow.AddSeconds(authorization.ExpiresIn);
        var interval = Math.Max(authorization.Interval, 5);
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromSeconds(interval), cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://github.com/login/oauth/access_token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = ClientId,
                    ["device_code"] = authorization.DeviceCode,
                    ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code"
                })
            };
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await Http.SendAsync(request, cancellationToken);
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.TryGetProperty("access_token", out var accessToken))
            {
                var payload = JsonSerializer.Serialize(new StoredTokens(accessToken.GetString()!,
                    root.TryGetProperty("refresh_token", out var refresh) ? refresh.GetString() : null,
                    DateTime.UtcNow.AddSeconds(root.TryGetProperty("expires_in", out var expires) ? expires.GetInt32() : 28800)));
                DpapiStore.Save(TokenPath, Encoding.UTF8.GetBytes(payload));
                return await GetUserLoginAsync(cancellationToken);
            }
            var error = root.TryGetProperty("error", out var errorElement) ? errorElement.GetString() : "unknown_error";
            switch (error)
            {
                case "authorization_pending": status("Ожидаем подтверждения на GitHub…"); break;
                case "slow_down": interval += 5; status("GitHub просит увеличить интервал проверки…"); break;
                case "expired_token": throw new TimeoutException("Код GitHub истёк. Запусти подключение ещё раз.");
                case "access_denied": throw new InvalidOperationException("Авторизация GitHub отменена.");
                default: throw new InvalidOperationException("GitHub вернул ошибку авторизации: " + error);
            }
        }
        throw new TimeoutException("Время подтверждения GitHub истекло. Запусти подключение ещё раз.");
    }

    public static async Task<string> GetUserLoginAsync(CancellationToken cancellationToken = default)
    {
        var tokens = await GetValidTokensAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/user");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        request.Headers.UserAgent.ParseAdd("ASTER-AI-Workstation");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await Http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        return document.RootElement.GetProperty("login").GetString() ?? "GitHub";
    }

    public static void Disconnect()
    {
        try { if (File.Exists(TokenPath)) File.Delete(TokenPath); } catch { }
    }

    private static async Task<StoredTokens> GetValidTokensAsync(CancellationToken cancellationToken)
    {
        var tokens = LoadTokens();
        if (tokens.ExpiresUtc > DateTime.UtcNow.AddMinutes(2) || string.IsNullOrWhiteSpace(tokens.RefreshToken))
            return tokens;

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://github.com/login/oauth/access_token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = ClientId,
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = tokens.RefreshToken
            })
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var response = await Http.SendAsync(request, cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (!root.TryGetProperty("access_token", out var access))
            throw new InvalidOperationException("GitHub не смог обновить токен. Подключи аккаунт повторно.");
        var updated = new StoredTokens(access.GetString()!,
            root.TryGetProperty("refresh_token", out var refresh) ? refresh.GetString() : tokens.RefreshToken,
            DateTime.UtcNow.AddSeconds(root.TryGetProperty("expires_in", out var expires) ? expires.GetInt32() : 28800));
        DpapiStore.Save(TokenPath, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(updated)));
        return updated;
    }

    private static StoredTokens LoadTokens()
    {
        if (!File.Exists(TokenPath)) throw new InvalidOperationException("GitHub ещё не подключён.");
        var bytes = DpapiStore.Load(TokenPath);
        return JsonSerializer.Deserialize<StoredTokens>(Encoding.UTF8.GetString(bytes))
            ?? throw new InvalidDataException("Не удалось прочитать авторизацию GitHub.");
    }

    private sealed record StoredTokens(string AccessToken, string? RefreshToken, DateTime ExpiresUtc);

    private static class DpapiStore
    {
        [StructLayout(LayoutKind.Sequential)] private struct DataBlob { public int Length; public IntPtr Data; }
        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(ref DataBlob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);
        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptUnprotectData(ref DataBlob input, out IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);

        public static void Save(string path, byte[] clear)
        {
            var input = ToBlob(clear);
            try
            {
                if (!CryptProtectData(ref input, "ASTER GitHub token", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out var output))
                    throw new CryptographicException(Marshal.GetLastWin32Error());
                try
                {
                    var encrypted = new byte[output.Length];
                    Marshal.Copy(output.Data, encrypted, 0, output.Length);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllBytes(path, encrypted);
                }
                finally { LocalFree(output.Data); }
            }
            finally { FreeInput(input); }
        }

        public static byte[] Load(string path)
        {
            var input = ToBlob(File.ReadAllBytes(path));
            try
            {
                if (!CryptUnprotectData(ref input, out var description, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out var output))
                    throw new CryptographicException(Marshal.GetLastWin32Error());
                try
                {
                    var clear = new byte[output.Length];
                    Marshal.Copy(output.Data, clear, 0, output.Length);
                    return clear;
                }
                finally
                {
                    LocalFree(output.Data);
                    if (description != IntPtr.Zero) LocalFree(description);
                }
            }
            finally { FreeInput(input); }
        }

        private static DataBlob ToBlob(byte[] bytes)
        {
            var pointer = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, pointer, bytes.Length);
            return new DataBlob { Length = bytes.Length, Data = pointer };
        }
        private static void FreeInput(DataBlob blob) { if (blob.Data != IntPtr.Zero) Marshal.FreeHGlobal(blob.Data); }
    }
}
