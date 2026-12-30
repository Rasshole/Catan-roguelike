using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace CatanRoguelike.Core.Net
{
    /// <summary>
    /// Unity Lobby + Relay entry point. External overrides win over the public project ID embedded in the game.
    /// The Unity-specific service implementation is registered by the Game assembly.
    /// </summary>
    public static class RelayNetSession
    {
        public const string DefaultProjectId = "7856bdb0-f93c-472a-9eee-33651f63d950";
        public static string LinkedProjectId { get; set; }
        public static IRelayServices Services { get; set; }

        public const string EnvVar = "CATAN_UNITY_PROJECT_ID";
        public const string LocalFileName = "CatanRelay.json";

        public const string UnavailableMessage =
            "Playing from different homes needs a Unity project ID (Lobby + Relay), so friends can join with a code "
            + "without accounts or router setup. None is configured on this computer, so internet play is off. "
            + "You can still play on the same Wi-Fi, or on this computer, by creating a game and sharing the 6-character code.";

        /// <summary>
        /// Env var, then CatanRelay.json, then the Unity project setting, then the built-in public project ID.
        /// </summary>
        public static string FindProjectId()
        {
            string external = FindOverride();
            if (!string.IsNullOrEmpty(external))
                return external;
            return !string.IsNullOrWhiteSpace(LinkedProjectId) ? LinkedProjectId.Trim() : DefaultProjectId;
        }

        public static string FindOverride()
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

        public static Task<RelayConnection> HostAsync(string name, int seatCount, string clientId,
            CancellationToken cancellation = default)
        {
            return RelayConnection.HostAsync(RequireServices(), name, seatCount, clientId, cancellation);
        }

        public static Task<RelayConnection> JoinAsync(string joinCode, string name, string clientId,
            CancellationToken cancellation = default)
        {
            return RelayConnection.JoinAsync(RequireServices(), joinCode, name, clientId, cancellation);
        }

        private static IRelayServices RequireServices()
        {
            if (!IsConfigured || Services == null)
                throw new RelayUnavailableException(UnavailableMessage);
            return Services;
        }

        // Kept for callers of the old synchronous API. Internet connections are asynchronous.
        public static INetSession Host(string name, int seatCount, string clientId) => ThrowUnavailable();
        public static INetSession Join(string joinCode, string name, string clientId) => ThrowUnavailable();

        private static INetSession ThrowUnavailable() =>
            throw new RelayUnavailableException(UnavailableMessage);

        internal static async Task AwaitAsync(Task task, CancellationToken cancellation, int timeoutMs)
        {
            await Wait(task, cancellation, timeoutMs);
        }

        internal static async Task<T> AwaitAsync<T>(Task<T> task, CancellationToken cancellation, int timeoutMs,
            Func<T, Task> cleanupLate = null)
        {
            try
            {
                await Wait(task, cancellation, timeoutMs);
                return await task;
            }
            catch (Exception ex) when (ex is TimeoutException || ex is OperationCanceledException)
            {
                if (cleanupLate != null)
                {
                    if (task.Status == TaskStatus.RanToCompletion)
                        await cleanupLate(task.Result);
                    else if (!task.IsCompleted)
                        _ = CleanupLater(task, cleanupLate);
                }
                throw;
            }
        }

        private static async Task CleanupLater<T>(Task<T> task, Func<T, Task> cleanup)
        {
            try
            {
                T value = await task;
                await cleanup(value);
            }
            catch (Exception) { }
        }

        private static async Task Wait(Task task, CancellationToken cancellation, int timeoutMs)
        {
            cancellation.ThrowIfCancellationRequested();
            if (task.IsCompleted)
            {
                await task;
                return;
            }
            var cancelled = new TaskCompletionSource<bool>();
            using (var timeout = new CancellationTokenSource())
            using (cancellation.Register(() => cancelled.TrySetResult(true)))
            {
                Task delay = Task.Delay(timeoutMs, timeout.Token);
                Task done = await Task.WhenAny(task, delay, cancelled.Task);
                timeout.Cancel();
                if (done == task)
                {
                    cancellation.ThrowIfCancellationRequested();
                    await task;
                    return;
                }
                if (cancellation.IsCancellationRequested)
                    throw new OperationCanceledException(cancellation);
                throw new TimeoutException("The internet service did not respond in time.");
            }
        }
    }
}
