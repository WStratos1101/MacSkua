// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using Skua.Core.Interfaces;
using Skua.Core.Models;
using Skua.Core.Models.GitHub;
using Skua.Core.Services;
using Skua.Core.Utils;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Skua.Tests;

[Collection("Secrets key")]
public sealed class SecurityHardeningTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("macskua-sec-tests-").FullName;
    private readonly string _previousKeyFile = CryptoUtils.KeyFilePath;

    public SecurityHardeningTests()
    {
        CryptoUtils.KeyFilePath = Path.Combine(_directory, "secrets.key");
    }

    public void Dispose()
    {
        CryptoUtils.KeyFilePath = _previousKeyFile;
        try { Directory.Delete(_directory, true); } catch { }
    }

    [Fact]
    public void ClientSettings_DefaultsRemoteControlDisabled()
    {
        ClientSettings settings = new();
        Assert.False(settings.RemoteControlServerEnabled);
    }

    [Fact]
    public void ProtectedStringJsonConverter_EncryptsTokensOnDisk_AndLoadsLegacyPlaintext()
    {
        SharedSettings shared = new() { UserGitHubToken = "ghp_ExampleSecretToken123456" };
        string sharedJson = JsonSerializer.Serialize(shared);
        Assert.DoesNotContain("ghp_ExampleSecretToken123456", sharedJson);
        Assert.Contains("enc2:", sharedJson);

        SharedSettings loadedShared = JsonSerializer.Deserialize<SharedSettings>(sharedJson)!;
        Assert.Equal("ghp_ExampleSecretToken123456", loadedShared.UserGitHubToken);

        SharedSettings legacyShared = JsonSerializer.Deserialize<SharedSettings>(
            """{"UserGitHubToken":"ghp_LegacyPlainToken999"}""")!;
        Assert.Equal("ghp_LegacyPlainToken999", legacyShared.UserGitHubToken);

        ClientSettings client = new() { RemoteControlAuthToken = "rc_secret_token_abc123" };
        string clientJson = JsonSerializer.Serialize(client);
        Assert.DoesNotContain("rc_secret_token_abc123", clientJson);
        Assert.Contains("enc2:", clientJson);

        ClientSettings loadedClient = JsonSerializer.Deserialize<ClientSettings>(clientJson)!;
        Assert.Equal("rc_secret_token_abc123", loadedClient.RemoteControlAuthToken);
    }

    [Fact]
    public void ScriptInfo_BlocksPathTraversalOutsideScriptsDirectory()
    {
        Assert.False(ScriptInfo.TryResolveSafeLocalPath("../../Modules/SKADI/MacSkua.Skadi.dll", out _));
        Assert.False(ScriptInfo.TryResolveSafeLocalPath("../evil.cs", out _));
        Assert.False(ScriptInfo.TryResolveSafeLocalPath("/etc/passwd", out _));

        ScriptInfo malicious = new() { FilePath = "../../Modules/SKADI/MacSkua.Skadi.dll" };
        Assert.Equal(string.Empty, malicious.LocalFile);
        Assert.False(malicious.Downloaded);

        Assert.True(ScriptInfo.TryResolveSafeLocalPath("CoreBots.cs", out string safe1));
        Assert.EndsWith("CoreBots.cs", safe1);
        Assert.True(ScriptInfo.TryResolveSafeLocalPath("Seasonal/EventBot.cs", out string safe2));
        Assert.EndsWith("EventBot.cs", safe2);
    }

    [Fact]
    public void RemoteControlService_DoesNotStartWhenDisabledByDefault()
    {
        var settings = new FakeSettingsService();
        using var service = new RemoteControlService(settings, new EmptyServiceProvider());
        service.Start();
        Assert.False(service.IsRunning);
    }

    [Fact]
    public async Task RemoteControlService_EnforcesBearerAuth_DisablesWildcardCors_AndBlocksTraversal()
    {
        int freePort;
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            freePort = ((IPEndPoint)probe.LocalEndpoint).Port;
        }

        var settings = new FakeSettingsService();
        settings.Client.RemoteControlServerEnabled = true;
        settings.Client.RemoteControlPort = freePort;
        settings.Client.RemoteControlAuthToken = string.Empty;

        using var service = new RemoteControlService(settings, new EmptyServiceProvider());
        service.Start();
        try
        {
            Assert.True(service.IsRunning);
            string token = settings.Client.RemoteControlAuthToken;
            Assert.False(string.IsNullOrWhiteSpace(token));
            Assert.True(token.Length >= 32);

            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{service.Port}") };

            using (HttpResponseMessage unauth = await http.GetAsync("/api/ping"))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);
                Assert.False(unauth.Headers.Contains("Access-Control-Allow-Origin"));
            }

            using (var badReq = new HttpRequestMessage(HttpMethod.Get, "/api/ping"))
            {
                badReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "wrong_token");
                using HttpResponseMessage badResp = await http.SendAsync(badReq);
                Assert.Equal(HttpStatusCode.Unauthorized, badResp.StatusCode);
            }

            using (var okReq = new HttpRequestMessage(HttpMethod.Get, "/api/ping"))
            {
                okReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using HttpResponseMessage okResp = await http.SendAsync(okReq);
                Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);
                Assert.False(okResp.Headers.Contains("Access-Control-Allow-Origin"));
            }

            using (var keyReq = new HttpRequestMessage(HttpMethod.Get, "/api/ping"))
            {
                keyReq.Headers.Add("X-Api-Key", token);
                using HttpResponseMessage keyResp = await http.SendAsync(keyReq);
                Assert.Equal(HttpStatusCode.OK, keyResp.StatusCode);
            }

            using (var travReq = new HttpRequestMessage(HttpMethod.Post, "/api/scripts/load"))
            {
                travReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                travReq.Content = new StringContent("""{"path":"../../../etc/passwd"}""", Encoding.UTF8, "application/json");
                using HttpResponseMessage travResp = await http.SendAsync(travReq);
                Assert.Equal(HttpStatusCode.BadRequest, travResp.StatusCode);
            }
        }
        finally
        {
            service.Stop();
        }
    }

    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    private sealed class FakeSettingsService : ISettingsService
    {
        public SharedSettings Shared { get; } = new();
        public ClientSettings Client { get; } = new();
        public ManagerSettings Manager { get; } = new();

        public SharedSettings GetShared() => Shared;
        public ClientSettings GetClient() => Client;
        public ManagerSettings GetManager() => Manager;

        public void Set<T>(string key, T value)
        {
            if (key == "RemoteControlAuthToken" && value is string s)
                Client.RemoteControlAuthToken = s;
        }

        public T? Get<T>(string key) => default;
        public T Get<T>(string key, T defaultValue) => defaultValue;
        public void Initialize(AppRole role) { }
        public void SetApplicationVersion() { }
        public void ReloadSettings() { }
        public bool TryReloadSettings() => true;
        public bool TryUpdate<T>(string key, T defaultValue, Func<T, T> change, out T result)
        {
            result = change(defaultValue);
            return true;
        }
    }
}
