using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.Queue;

public class PluginConfiguration : BasePluginConfiguration
{
}

public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
    }

    public override string Name => "Queue";

    public override string Description => "Shows library scans, waiting refreshes and subtitle work.";

    public override Guid Id => Guid.Parse("6f0d0c52-3a8e-4a57-9d1b-7b2f4f7c1e90");

    public IEnumerable<PluginPageInfo> GetPages() => new[]
    {
        new PluginPageInfo
        {
            Name = "Queue",
            DisplayName = "Queue",
            EnableInMainMenu = true,
            MenuIcon = "pending_actions",
            EmbeddedResourcePath = "Jellyfin.Plugin.Queue.Web.queue.html"
        },
        new PluginPageInfo
        {
            Name = "QueueJs",
            EmbeddedResourcePath = "Jellyfin.Plugin.Queue.Web.queue.js"
        }
    };
}

public class ServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<ActivityMonitor>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<ActivityMonitor>());
        serviceCollection.AddSingleton<SubtitleRequestFilter>();
        serviceCollection.AddSingleton<ItemRefreshFilter>();
        serviceCollection.Configure<MvcOptions>(options =>
        {
            options.Filters.AddService<SubtitleRequestFilter>();
            options.Filters.AddService<ItemRefreshFilter>();
        });
    }
}
