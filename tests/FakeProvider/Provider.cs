using System.Text;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.DependencyInjection;

namespace FakeProvider;

// Test only. Gives every video a subtitle, except those with "Broken" in the name, which fail.
public class Provider : ISubtitleProvider
{
    public string Name => "Fake";

    public IEnumerable<VideoContentType> SupportedMediaTypes => new[] { VideoContentType.Movie, VideoContentType.Episode };

    public Task<IEnumerable<RemoteSubtitleInfo>> Search(SubtitleSearchRequest request, CancellationToken cancellationToken)
        => Task.FromResult<IEnumerable<RemoteSubtitleInfo>>(File.Exists("/media/hold") ? Array.Empty<RemoteSubtitleInfo>() : new[]
        {
            new RemoteSubtitleInfo
            {
                Id = request.MediaPath.Contains("Broken", StringComparison.Ordinal) ? "bad" : "good",
                Name = "Test subtitle",
                ProviderName = Name,
                ThreeLetterISOLanguageName = request.Language,
                Format = "srt",
                IsHashMatch = true
            }
        });

    public Task<SubtitleResponse> GetSubtitles(string id, CancellationToken cancellationToken)
    {
        if (id.EndsWith("bad", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Simulated download failure");
        }

        var text = "1\n00:00:00,000 --> 00:00:01,000\nHello\n";
        return Task.FromResult(new SubtitleResponse
        {
            Format = "srt",
            Language = "eng",
            Stream = new MemoryStream(Encoding.UTF8.GetBytes(text))
        });
    }
}

public class Registrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
        => serviceCollection.AddSingleton<ISubtitleProvider, Provider>();
}
