/*
Copyright(C) 2018

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU General Public License as published by
the Free Software Foundation, either version 3 of the License.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
GNU General Public License for more details.

You should have received a copy of the GNU General Public License
along with this program. If not, see<http://www.gnu.org/licenses/>.
*/

using System;
using System.Collections.Generic;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Jellyfin.Plugin.PlaybackReporting.Configuration;

namespace Jellyfin.Plugin.PlaybackReporting
{
    public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
    {
        public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer) : base(applicationPaths, xmlSerializer)
        {
            Instance = this;
        }

        public override string Name => "Playback Reporting";
        public override Guid Id => new Guid("5c534381-91a3-43cb-907a-35aa02eb9d2c");
        public override string Description => "Show reports for playback activity";
        public static Plugin? Instance { get; private set; }
        public PluginConfiguration PluginConfiguration => Configuration;

        public IEnumerable<PluginPageInfo> GetPages()
        {
            // Keep the existing tab URLs, but share the layout, styles, and
            // controller so date handling and refresh behavior stay identical.
            foreach (var name in new[]
            {
                "user_report",
                "user_playback_report",
                "breakdown_report",
                "hourly_usage_report",
                "duration_histogram_report"
            })
            {
                yield return new PluginPageInfo
                {
                    Name = name,
                    EmbeddedResourcePath = GetType().Namespace + ".Pages.playback_reporting.html",
                    EnableInMainMenu = name == "user_report"
                };
            }

            foreach (var file in new[]
            {
                "playback_reporting.js",
                "report_users.js",
                "report_streams.js",
                "report_charts.js",
                "report_ui.js",
                "playback_reporting.css",
                "playback_report_settings.html",
                "playback_report_settings.js",
                "custom_query.html",
                "custom_query.js"
            })
            {
                yield return new PluginPageInfo
                {
                    Name = file.EndsWith(".html", StringComparison.Ordinal) ? file[..^5] : file,
                    EmbeddedResourcePath = GetType().Namespace + ".Pages." + file
                };
            }
        }
    }
}
