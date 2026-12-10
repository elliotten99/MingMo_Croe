using System;
using UnityEngine;

namespace MingMo.UnityHost
{
    public static class WorldSmokePlayer
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Run()
        {
            if (Application.isEditor) return;
            var args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, "-mingmoSmoke") < 0) return;

            try
            {
#if ENABLE_IL2CPP
                const string backend = "IL2CPP";
#elif ENABLE_MONO
                const string backend = "Mono";
#else
                const string backend = "unknown";
#endif
                WorldSmoke.Run(SmokeArguments.Get(args, "-mingmoSmoke"),
                    SmokeArguments.Get(args, "-mingmoLoad"), backend, Application.unityVersion);
                Application.Quit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Application.Quit(1);
            }
        }
    }

    public static class SmokeArguments
    {
        public static string Get(string[] args, string name)
        {
            int index = Array.IndexOf(args, name);
            if (index < 0) return null;
            if (index + 1 == args.Length || args[index + 1].StartsWith("-", StringComparison.Ordinal))
                throw new ArgumentException("Missing value for " + name);
            return args[index + 1];
        }
    }
}
