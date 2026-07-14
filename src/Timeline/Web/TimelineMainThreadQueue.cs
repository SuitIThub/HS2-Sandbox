using System;
using System.Collections.Concurrent;

namespace HS2SandboxPlugin
{
    /// <summary>Marshals work from HTTP background threads onto the Unity main thread.</summary>
    internal static class TimelineMainThreadQueue
    {
        private static readonly ConcurrentQueue<Action> _queue = new();

        public static void Enqueue(Action action)
        {
            if (action != null) _queue.Enqueue(action);
        }

        public static void Drain(int maxItems = 8)
        {
            int processed = 0;
            while (processed < maxItems && _queue.TryDequeue(out Action? action))
            {
                processed++;
                try { action?.Invoke(); }
                catch (Exception ex) { SandboxServices.Log.LogError($"TimelineMainThreadQueue: {ex.Message}"); }
            }
        }

        /// <summary>Runs <paramref name="action"/> on the main thread and blocks until done.</summary>
        public static T RunSync<T>(Func<T> action, T fallback = default!)
        {
            if (TimelineWebServer.IsMainThread)
                return action();

            T? result = default;
            Exception? error = null;
            using var done = new System.Threading.ManualResetEventSlim(false);
            Enqueue(() =>
            {
                try { result = action(); }
                catch (Exception ex) { error = ex; }
                finally { done.Set(); }
            });
            done.Wait(TimeSpan.FromSeconds(120));
            if (!done.IsSet)
                throw new TimeoutException("Main thread did not process the web request in time (game busy or timeline very large).");
            if (error != null) throw error;
            return result!;
        }

        public static void RunSync(Action action)
        {
            RunSync(() => { action(); return 0; });
        }
    }
}
