using System.Net;
using System.Text.Json.Nodes;

/// <summary>ntfy en memoria: anota lo que recibe. Down: cuántas peticiones fallan antes de volver.</summary>
sealed class FakeNtfy : HttpMessageHandler
{
    public readonly List<string> Log = [];
    public int Down;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage q, CancellationToken c) => Task.FromResult(Send(q, c));

    protected override HttpResponseMessage Send(HttpRequestMessage q, CancellationToken c)
    {
        if (Down-- > 0) throw new HttpRequestException("sin red");
        if (q.Method == HttpMethod.Delete) Log.Add($"DELETE {q.RequestUri!.AbsolutePath}");
        else
        {
            using var ms = new MemoryStream();
            q.Content!.CopyTo(ms, null, c);
            var b = JsonNode.Parse(ms.ToArray())!;
            Log.Add(b["title"] + (b["delay"] is { } d ? $"@{d}" : b["sequence_id"] == null ? $":{b["message"]}" : ""));
        }
        return new(HttpStatusCode.OK);
    }
}
