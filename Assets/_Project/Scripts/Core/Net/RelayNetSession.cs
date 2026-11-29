using System;
using System.IO;

namespace CatanRoguelike.Core.Net
{
    /// <summary>
    /// v149: Unity Lobby + Relay entry point. The real UGS calls live in the Game assembly (they need Unity
    /// packages). This Core façade always checks for a project ID first and throws a clear
    /// <see cref="RelayUnavailableException"/> when internet play is not configured, so the menu can fall back
    /// to LAN and show why.
    /// </summary>
    public static class RelayNetSession
    {
        public const string EnvVar = "CATAN_UNITY_PROJECT_ID";
        public const string LocalFileName = "CatanRelay.json";

        public const string UnavailableMessage =
            "Playing from different homes needs a Unity project ID (Lobby + Relay), so friends can join with a code "
            + "without accounts or router setup. None is configured on this computer, so internet play is off. "
            + "You can still play on the same Wi-Fi, or on this computer, by creating a game and sharing the 6-character code.";

        /// <summary>
        /// A Unity Cloud project ID if one was provided outside the repo (env var or an untracked local file).
        /// Never read from a committed asset.
        /// </summary>
        public static string FindProjectId()
        {
            string env = Environment.GetEnvironmentVariable(EnvVar);
            if (!string.IsNullOrWhiteSpace(env))
                return env.Trim();
            foreach (string dir in new[]
                     {
                         Directory.GetCurrentDirectory(),
                         AppContext.BaseDirectory,
                         Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                     })
            {
                if (string.IsNullOrEmpty(dir))
                    continue;
                string path = Path.Combine(dir, LocalFileName);
                if (!File.Exists(path))
                    continue;
                try
                {
                    string text = File.ReadAllText(path);
                    // Accept a bare id, or a tiny JSON object { "projectId": "..." }.
                    string id = text.Trim().Trim('"');
                    int key = id.IndexOf("projectId", StringComparison.OrdinalIgnoreCase);
                    if (key >= 0)
                    {
                        int colon = id.IndexOf(':', key);
                        if (colon >= 0)
                        {
                            int q1 = id.IndexOf('"', colon);
                            int q2 = q1 >= 0 ? id.IndexOf('"', q1 + 1) : -1;
                            if (q1 >= 0 && q2 > q1)
                                id = id.Substring(q1 + 1, q2 - q1 - 1);
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(id) && id.IndexOf('{') < 0)
                        return id.Trim();
                }
                catch (IOException)
                {
                    /* ignore a locked file */
                }
            }

            return null;
        }

        public static bool IsConfigured => !string.IsNullOrEmpty(FindProjectId());

        public static INetSession Host(string name, int seatCount, string clientId) =>
            ThrowUnavailable();

        public static INetSession Join(string joinCode, string name, string clientId) =>
            ThrowUnavailable();

        private static INetSession ThrowUnavailable()
        {
            string extra = IsConfigured
                ? " A project ID is set, but this build does not include the Unity Multiplayer packages yet, so Relay is still unavailable."
                : "";
            throw new RelayUnavailableException(UnavailableMessage + extra);
        }
    }
}
