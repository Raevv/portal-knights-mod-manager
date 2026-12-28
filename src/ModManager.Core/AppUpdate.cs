using System;
using System.Runtime.Serialization;
using System.Threading.Tasks;

namespace PkModManager.Core
{
    /// <summary>Checks if a newer version of this app exists. It never downloads or replaces the app.</summary>
    public static class AppUpdate
    {
        public const string RepoUrl = "https://github.com/Raevv/portal-knights-mod-manager/";
        public const string DownloadPage = RepoUrl + "releases/latest";

        [DataContract]
        private class AppInfo
        {
            [DataMember(Name = "version")] public string Version = null;
        }

        /// <summary>Returns the newer version, or null. Being offline is not an error here.</summary>
        public static async Task<Version> FindAsync(RepoHttp http, Version current, Log log)
        {
            try
            {
                byte[] data = await http.GetAsync(DownloadPage + "/download/app.json", 64 * 1024).ConfigureAwait(false);
                return Version.TryParse(Json.Read<AppInfo>(data).Version, out var latest) && latest > current ? latest : null;
            }
            catch (Exception e) when (e is AppException || e is SerializationException || e is System.Xml.XmlException)
            {
                log.Write("App update check not possible: " + (e.InnerException ?? e).Message);
                return null;
            }
        }
    }
}
