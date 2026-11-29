using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Net.Sockets;

namespace ASTER.Workstation.App;

internal static class GitHubOAuthClient
{
    private const string ClientId = "Iv23lipExiGKKpH2O1Dh";
    private const string RedirectUri = "http://127.0.0.1:17844/github/callback";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ASTER", "GitHub");
    private static readonly string TokenPath = Path.Combine(Root, "token.dat");
    private static readonly string SecretPath = Path.Combine(Root, "client-secret.dat");

    public static bool HasClientSecret()
    {
        try { return File.Exists(SecretPath) && !string.IsNullOrWhiteSpace(Encoding.UTF8.GetString(DpapiStore.Load(SecretPath))); }
        catch { return false; }
    }

    public static void SaveClientSecret(string secret)
    {
        if (string.IsNullOrWhiteSpace(secret)) throw new ArgumentException("Вставь Client Secret из настроек GitHub App.");
        DpapiStore.Save(SecretPath, Encoding.UTF8.GetBytes(secret.Trim()));
    }

    public static async Task<string> ConnectAsync(Action<string> status, CancellationToken cancellationToken)
    {
        var clientSecret = LoadClientSecret();
        using var listener = new TcpListener(IPAddress.Loopback, 17844);
        listener.Start();

        var state = Base64Url(RandomNumberGenerator.GetBytes(32));
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        var authorize = "https://github.com/login/oauth/authorize?" + BuildQuery(new Dictionary<string, string>
        {
            ["client_id"] = ClientId,
            ["redirect_uri"] = RedirectUri,
            ["state"] = state,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256"
        });

        status("Открываем GitHub. Войди в аккаунт и подтверди доступ ASTER…");
        Process.Start(new ProcessStartInfo(authorize) { UseShellExecute = true });

        using var registration = cancellationToken.Register(() => { try { listener.Stop(); } catch { } });
        using var client = await listener.AcceptTcpClientAsync(cancellationToken);
        var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true);
        var requestLine = await reader.ReadLineAsync(cancellationToken);
        string? header;
        do { header = await reader.ReadLineAsync(cancellationToken); } while (!string.IsNullOrEmpty(header));
        if (string.IsNullOrWhiteSpace(requestLine)) throw new InvalidOperationException("GitHub вернул пустой callback.");
        var parts = requestLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !parts[1].StartsWith("/github/callback?", StringComparison.Ordinal))
            throw new InvalidOperationException("Получен неожиданный адрес возврата GitHub.");
        var query = ParseQuery(parts[1]);
        var returnedState = query.GetValueOrDefault("state");
        var code = query.GetValueOrDefault("code");
        var error = query.GetValueOrDefault("error");
        if (!string.IsNullOrEmpty(error))
        {
            await WriteCallbackResponseAsync(stream, "GitHub отменил авторизацию. Вернись в ASTER.", cancellationToken);
            throw new InvalidOperationException("GitHub отменил авторизацию: " + error);
        }
        if (string.IsNullOrWhiteSpace(code) || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(state), Encoding.UTF8.GetBytes(returnedState ?? "")))
        {
            await WriteCallbackResponseAsync(stream, "Проверка безопасности не пройдена. Вернись в ASTER.", cancellationToken);
            throw new InvalidOperationException("Ответ GitHub не прошёл проверку безопасности (state).");
        }
        await WriteCallbackResponseAsync(stream, "GitHub подключён к ASTER. Можно закрыть это окно и вернуться в приложение.", cancellationToken);

            status("Получен ответ GitHub. Завершаем защищённый обмен токена…");
            using var tokenRequest = new HttpRequestMessage(HttpMethod.Post, "https://github.com/login/oauth/access_token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = ClientId,
                    ["client_secret"] = clientSecret,
                    ["code"] = code,
                    ["redirect_uri"] = RedirectUri,
                    ["code_verifier"] = verifier
                })
            };
            tokenRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var tokenResponse = await Http.SendAsync(tokenRequest, cancellationToken);
            var json = await tokenResponse.Content.ReadAsStringAsync(cancellationToken);
            tokenResponse.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.TryGetProperty("error", out var errorValue))
                throw new InvalidOperationException("GitHub не выдал токен: " + errorValue.GetString());
            if (!root.TryGetProperty("access_token", out var access))
                throw new InvalidOperationException("GitHub не вернул токен доступа.");

            var tokens = new StoredTokens(access.GetString()!,
                root.TryGetProperty("refresh_token", out var refresh) ? refresh.GetString() : null,
                DateTime.UtcNow.AddSeconds(root.TryGetProperty("expires_in", out var expires) ? expires.GetInt32() : 28800));
            DpapiStore.Save(TokenPath, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(tokens)));
            return await GetUserLoginAsync(cancellationToken);
        }
        catch
        {
            try
            {
                var fail = Encoding.UTF8.GetBytes("<!doctype html><meta charset='utf-8'><body style='font:16px Segoe UI;padding:40px'>Не удалось подключить GitHub. Вернись в ASTER и проверь сообщение об ошибке.</body>");
                response.ContentType = "text/html; charset=utf-8";
                response.ContentLength64 = fail.Length;
                await response.OutputStream.WriteAsync(fail, CancellationToken.None);
                response.Close();
            }
            catch { }
            throw;
        }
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

    private static string LoadClientSecret()
    {
        if (!File.Exists(SecretPath)) throw new InvalidOperationException("Сначала сохрани Client Secret в настройках GitHub ASTER.");
        return Encoding.UTF8.GetString(DpapiStore.Load(SecretPath));
    }

    private static async Task<StoredTokens> GetValidTokensAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(TokenPath)) throw new InvalidOperationException("GitHub ещё не подключён.");
        var tokens = JsonSerializer.Deserialize<StoredTokens>(Encoding.UTF8.GetString(DpapiStore.Load(TokenPath)))
            ?? throw new InvalidDataException("Не удалось прочитать авторизацию GitHub.");
        if (tokens.ExpiresUtc > DateTime.UtcNow.AddMinutes(2) || string.IsNullOrWhiteSpace(tokens.RefreshToken)) return tokens;

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://github.com/login/oauth/access_token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = ClientId, ["client_secret"] = LoadClientSecret(),
                ["grant_type"] = "refresh_token", ["refresh_token"] = tokens.RefreshToken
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

    private static Dictionary<string, string> ParseQuery(string target)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var queryStart = target.IndexOf('?');
        if (queryStart < 0) return result;
        foreach (var pair in target[(queryStart + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pieces = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(pieces[0].Replace('+', ' '));
            var value = pieces.Length > 1 ? Uri.UnescapeDataString(pieces[1].Replace('+', ' ')) : "";
            result[key] = value;
        }
        return result;
    }

    private static async Task WriteCallbackResponseAsync(NetworkStream stream, string message, CancellationToken cancellationToken)
    {
        var body = Encoding.UTF8.GetBytes("<!doctype html><html><meta charset='utf-8'><body style='font:16px Segoe UI;background:#101820;color:#e8f4ff;padding:48px'><h2>" + WebUtility.HtmlEncode(message) + "</h2></body></html>");
        var header = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nConnection: close\r\nContent-Length: " + body.Length + "\r\n\r\n");
        await stream.WriteAsync(header, cancellationToken);
        await stream.WriteAsync(body, cancellationToken);
    }

    private static string BuildQuery(Dictionary<string, string> values) =>
        string.Join("&", values.Select(x => Uri.EscapeDataString(x.Key) + "=" + Uri.EscapeDataString(x.Value)));
    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private sealed record StoredTokens(string AccessToken, string? RefreshToken, DateTime ExpiresUtc);

    private static class DpapiStore
    {
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct DataBlob { public int Length; public IntPtr Data; }
        [System.Runtime.InteropServices.DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(ref DataBlob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);
        [System.Runtime.InteropServices.DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptUnprotectData(ref DataBlob input, out IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);

        public static void Save(string path, byte[] clear)
        {
            var input = ToBlob(clear);
            try
            {
                if (!CryptProtectData(ref input, "ASTER GitHub secret", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out var output))
                    throw new CryptographicException(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
                try
                {
                    var encrypted = new byte[output.Length];
                    System.Runtime.InteropServices.Marshal.Copy(output.Data, encrypted, 0, output.Length);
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
                    throw new CryptographicException(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
                try
                {
                    var clear = new byte[output.Length];
                    System.Runtime.InteropServices.Marshal.Copy(output.Data, clear, 0, output.Length);
                    return clear;
                }
                finally { LocalFree(output.Data); if (description != IntPtr.Zero) LocalFree(description); }
            }
            finally { FreeInput(input); }
        }

        private static DataBlob ToBlob(byte[] bytes)
        {
            var pointer = System.Runtime.InteropServices.Marshal.AllocHGlobal(bytes.Length);
            System.Runtime.InteropServices.Marshal.Copy(bytes, 0, pointer, bytes.Length);
            return new DataBlob { Length = bytes.Length, Data = pointer };
        }
        private static void FreeInput(DataBlob blob) { if (blob.Data != IntPtr.Zero) System.Runtime.InteropServices.Marshal.FreeHGlobal(blob.Data); }
    }
}
