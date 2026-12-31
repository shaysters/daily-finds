using System.Net;

namespace DailyFinds;

/// <summary>The service for sync codes, for the tests of the windows.</summary>
internal sealed class PretendShelf
{
    internal readonly Dictionary<string, (int Version, byte[]? Copy)> Kept = [];
    internal bool Offline { get; set; }
    internal HttpMessageHandler Door() => new Way(this);

    private sealed class Way(PretendShelf shelf) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken c)
        {
            if (shelf.Offline || !request.RequestUri!.AbsolutePath.StartsWith("/v1/", StringComparison.Ordinal)) throw new HttpRequestException("offline");
            byte[] body = request.Content == null ? [] : await request.Content.ReadAsByteArrayAsync(c);
            string place = request.RequestUri.AbsolutePath.Split('/')[2];
            bool there = shelf.Kept.TryGetValue(place, out var row);
            if (request.Method != HttpMethod.Put && !there) return new(HttpStatusCode.NotFound);
            if (there && row.Copy == null) return new(HttpStatusCode.Gone);
            if (request.Method == HttpMethod.Post) { shelf.Kept[place] = (0, null); return new(HttpStatusCode.NoContent); }
            if (request.Method == HttpMethod.Delete) { shelf.Kept.Remove(place); return new(HttpStatusCode.NoContent); }
            if (request.Method == HttpMethod.Put)
            {
                if (there && request.Headers.IfMatch.ToString() != $"\"{row.Version}\"") return new(HttpStatusCode.PreconditionFailed);
                shelf.Kept[place] = row = (row.Version + 1, body);
            }
            var answer = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(row.Copy!) };
            answer.Headers.ETag = new($"\"{row.Version}\"");
            return answer;
        }
    }
}
