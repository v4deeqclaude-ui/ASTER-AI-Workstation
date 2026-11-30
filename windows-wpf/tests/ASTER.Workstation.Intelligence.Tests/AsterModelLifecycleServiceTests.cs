using System.Net;
using System.Text;
using ASTER.Workstation.App;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AsterModelLifecycleServiceTests
{
    [Fact]
    public async Task GetSnapshot_DistinguishesInstalledAndLoadedModels()
    {
        var handler = new QueueHandler(
            _ => Json(HttpStatusCode.OK, """{"models":[{"name":"qwen3:1.7b"},{"name":"qwen3.5:4b"}]}"""),
            _ => Json(HttpStatusCode.OK, """{"models":[{"name":"qwen3:1.7b","size":12345,"expires_at":"2026-11-30T20:00:00Z"}]}"""));
        var service = new AsterModelLifecycleService(new HttpClient(handler));

        var snapshot = await service.GetSnapshotAsync("http://localhost:11434");

        Assert.True(snapshot.IsReachable);
        Assert.True(snapshot.RunningStateKnown);
        Assert.True(snapshot.Models.Single(x => x.Name == "qwen3:1.7b").IsLoaded);
        Assert.False(snapshot.Models.Single(x => x.Name == "qwen3.5:4b").IsLoaded);
        Assert.Equal(12345, snapshot.Models.Single(x => x.Name == "qwen3:1.7b").LoadedSizeBytes);
    }

    [Fact]
    public async Task PrepareModelRequest_UnloadsOnlyPreviousAsterManagedModel()
    {
        var requests = new List<string>();
        var handler = new QueueHandler(
            request =>
            {
                requests.Add(request.Method + " " + request.RequestUri!.AbsolutePath);
                return Json(HttpStatusCode.OK, """{"model":"qwen3:1.7b","done":true,"done_reason":"unload"}""");
            },
            request =>
            {
                requests.Add(request.Method + " " + request.RequestUri!.AbsolutePath);
                return Json(HttpStatusCode.OK, """{"models":[]}""");
            });
        var service = new AsterModelLifecycleService(new HttpClient(handler));
        service.RecordSuccessfulUse("http://localhost:11434", "qwen3:1.7b", trackForAutomaticUnload: true);

        await service.PrepareModelRequestAsync("http://localhost:11434", "qwen3.5:4b", allowAutomaticUnload: true);

        Assert.Equal(new[] { "POST /api/generate", "GET /api/ps" }, requests);
        Assert.Contains("keep_alive", handler.RequestBodies.Single());
        Assert.Contains("\"keep_alive\":0", handler.RequestBodies.Single());
    }

    [Fact]
    public async Task PrepareModelRequest_KeepsAutomaticUnloadDisabledByDefault()
    {
        var handler = new QueueHandler(_ => throw new Xunit.Sdk.XunitException("No HTTP request expected."));
        var service = new AsterModelLifecycleService(new HttpClient(handler));
        service.RecordSuccessfulUse("http://localhost:11434", "qwen3:1.7b", trackForAutomaticUnload: true);

        await service.PrepareModelRequestAsync("http://localhost:11434", "qwen3.5:4b");

        Assert.Empty(handler.RequestBodies);
    }

    [Fact]
    public async Task PrepareModelRequest_DoesNotUnloadOnFirstRequest()
    {
        var handler = new QueueHandler(_ => throw new Xunit.Sdk.XunitException("No HTTP request expected."));
        var service = new AsterModelLifecycleService(new HttpClient(handler));

        await service.PrepareModelRequestAsync("http://localhost:11434", "qwen3.5:4b");

        Assert.Empty(handler.RequestBodies);
    }

    [Fact]
    public async Task PrepareModelRequest_DoesNotUnloadWhenSelectedModelIsUnchanged()
    {
        var handler = new QueueHandler(_ => throw new Xunit.Sdk.XunitException("No HTTP request expected."));
        var service = new AsterModelLifecycleService(new HttpClient(handler));
        service.RecordSuccessfulUse("http://localhost:11434", "qwen3.5:4b", trackForAutomaticUnload: true);

        await service.PrepareModelRequestAsync("http://localhost:11434", "qwen3.5:4b", allowAutomaticUnload: true);

        Assert.Empty(handler.RequestBodies);
    }

    [Fact]
    public async Task PrepareModelRequest_FailsClosedWhenOllamaStillReportsPreviousModel()
    {
        var handler = new QueueHandler(
            _ => Json(HttpStatusCode.OK, """{"model":"qwen3:1.7b","done":true,"done_reason":"unload"}"""),
            _ => Json(HttpStatusCode.OK, """{"models":[{"name":"qwen3:1.7b"}]}"""));
        var service = new AsterModelLifecycleService(new HttpClient(handler));
        service.RecordSuccessfulUse("http://localhost:11434", "qwen3:1.7b", trackForAutomaticUnload: true);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.PrepareModelRequestAsync("http://localhost:11434", "qwen3.5:4b", allowAutomaticUnload: true));

        Assert.Contains("всё ещё присутствует", error.Message);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class QueueHandler(params Func<HttpRequestMessage, HttpResponseMessage>[] responses)
        : HttpMessageHandler
    {
        private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _responses = new(responses);
        public List<string> RequestBodies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.Content is not null)
                RequestBodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));
            if (_responses.Count == 0)
                throw new InvalidOperationException("Unexpected HTTP request.");
            return _responses.Dequeue()(request);
        }
    }
}
