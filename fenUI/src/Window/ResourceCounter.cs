using FenUISharp.Logging;

namespace FenUISharp
{
    public class FResourceCounter
    {
        internal static int winResourcesCount = 0;
        internal static int textureCount = 0;
        internal static int uiObjectCount;

        internal static Dictionary<string, int> auditedDisposables = new();
        internal static int surfaceCount;
        
        private static readonly object auditLock = new();

        public static void LogResources()
        {
            lock (auditLock)
            {
                FLogger.Log($"WindowResources: ${winResourcesCount}, Texture Count: ${textureCount}, Surface Count: ${surfaceCount}, UIObjects: ${uiObjectCount}");
                FLogger.Log($"======");
                for (int i = 0; i < auditedDisposables.Count; i++)
                {
                    var el = auditedDisposables.ToList()[i];
                    FLogger.Log($"${el.Key} has ${el.Value} active instances");
                }
                FLogger.Log($"======");
            }
        }


        internal static void IncrementAudited(Type type)
        {
            lock (auditLock)
            {
                var key = type.ToString();
                auditedDisposables.TryGetValue(key, out var count);
                auditedDisposables[key] = count + 1;
            }
        }

        internal static void DecrementAudited(Type type)
        {
            lock (auditLock)
            {
                var key = type.ToString();

                if (!auditedDisposables.TryGetValue(key, out var count))
                    return;

                if (count <= 1)
                    auditedDisposables.Remove(key);
                else
                    auditedDisposables[key] = count - 1;
            }
        }
    }
}