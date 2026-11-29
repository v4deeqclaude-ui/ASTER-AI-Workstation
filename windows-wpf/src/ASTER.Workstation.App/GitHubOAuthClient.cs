using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ASTER.Workstation.App;

internal static class GitHubOAuthClient
{
    private const string ClientId = "Iv23lipLipiExiGKKpH2O1Dh";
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
        using var listener = new HttpListener();
        listener.Prefixes.Add(RedirectUri[..RedirectUri.LastIndexOf('/') + 1]);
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
        HttpListenerContext context;
        try { context = await listener.GetContextAsync().WaitAsync(TimeSpan.FromMinutes(5), cancellationToken); }
        catch (TimeoutException) { throw new TimeoutException("Время ожидания входа истекло. Нажми «Подключить GitHub» ещё раз."); }
        catch (HttpListenerException) when (cancellationToken.IsCancellationRequested) { throw new OperationCanceledException(cancellationToken); }

        var request = context.Request;
        var response = context.Response;
        try
        {
            var returnedState = request.QueryString["state"];
            var code = request.QueryString["code"];
            var error = request.QueryString["error"];
            if (!string.IsNullOrEmpty(error))
                throw new InvalidOperationException("GitHub отменил авторизацию: " + error);
            if (string.IsNullOrWhiteSpace(code) || !CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(state), Encoding.UTF8.GetBytes(returnedState ?? "")))
                throw new InvalidOperationException("Ответ GitHub не прошёл проверку безопасности (state).");

            var html = "<!doctype html><html><meta charset='utf-8'><title>ASTER</title><body style='font:16px Segoe UI;background:#101820;color:#e8f4ff;padding:48px'><h2>GitHub подключён к ASTER</h2><p>Можно вернуться в приложение. Это окно можно закрыть.</p></body></html>";
            var bytes = Encoding.UTF8.GetBytes(html);
            response.ContentType = "text/html; charset=utf-8";
            response.ContentLength64 = bytes.Length;
            await response.OutputStream.WriteAsync(bytes, cancellationToken);
            response.Close();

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
