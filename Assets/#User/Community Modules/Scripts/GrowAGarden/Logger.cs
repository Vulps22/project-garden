//using System;
//using System.Diagnostics;
//using System.IO;
using Fusion;
using Vulps22.Test.GrowAGarden.Ownership;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Vulps22.Test.GrowAGarden
{
    public static class Logger
    {
        /*
        private static StreamWriter _writer;

        private static StreamWriter Writer
        {
            get
            {
                if (_writer != null) return _writer;

                string path = Path.Combine(Application.persistentDataPath, "growAGarden.log");
                _writer = new StreamWriter(path, append: true) { AutoFlush = true };
                _writer.WriteLine($"\n=== Session started {DateTime.Now:yyyy-MM-dd HH:mm:ss} ===");

                Application.quitting += () =>
                {
                    _writer.WriteLine($"=== Session ended {DateTime.Now:yyyy-MM-dd HH:mm:ss} ===");
                    _writer.Close();
                };

                return _writer;
            }
        }*/

        private static bool _sessionAnnounced;

        /// <summary>Raised by one after every upload by BuildNumberBump (Editor), so the log says which build is running.</summary>
        public const int BUILD = 69;

        /// <summary>
        /// Prints one banner at the top of this run's log, once, and the room on every scene load's join.
        ///
        /// The client log is append-only across sessions and routinely hundreds of megabytes, so
        /// every histogram and every grep is over *every* run the file remembers, not the one you
        /// just did. Two separate diagnoses have been made against a previous session's evidence
        /// and reported as if they described the current build. The banner is the line that makes
        /// "which run is this" answerable.
        ///
        /// Called on every scene load: the assembly outlives an instance change, and SceneNetworking
        /// drops its subscribers on reload, so the room is subscribed again each time.
        /// </summary>
        public static void BeginSession()
        {
            WorldBridge.NetworkReady -= AnnounceRoom;
            WorldBridge.NetworkReady += AnnounceRoom;

            if (_sessionAnnounced) return;
            _sessionAnnounced = true;
            UnityEngine.Debug.Log($"[GrowAGarden] Logging Session Started {System.DateTime.Now:yyyy-MM-dd HH:mm:ss} build {BUILD}");
        }

        /// <summary>The Photon session this client joined, printed on every join.</summary>
        private static void AnnounceRoom()
        {
            SessionInfo session = SceneNetworking.NetworkRunnerRef == null ? null : SceneNetworking.NetworkRunnerRef.SessionInfo;
            if (session == null || !session.IsValid)
            {
                UnityEngine.Debug.Log($"[GrowAGarden] Logging Session room unknown (no valid SessionInfo) build {BUILD}");
                return;
            }
            UnityEngine.Debug.Log($"[GrowAGarden] Logging Session room '{session.Name}' region {session.Region} visible {session.IsVisible} open {session.IsOpen} players {session.PlayerCount}/{session.MaxPlayers} build {BUILD}");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Log(string message)   => Write("LOG  ", message);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Info(string message)  => Write("INFO ", message);

        /// <summary>Verbose debugging, written only on a developer's client (DevTools.Developer.Has), so players' logs stay short.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Debug(string message)
        {
            if (DevTools.Developer.Has(PlayerManager.LocalPlayerId)) Write("DEBUG", message);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Warn(string message)  => Write("WARN ", message);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Error(string message) => Write("ERROR", message);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Write(string level, string message)
        {
            // No stack trace but on errors: Unity walks the stack for every line otherwise, which costs more than the line.
            LogOption option = level == "ERROR" ? LogOption.None : LogOption.NoStacktrace;
            UnityEngine.Debug.LogFormat(UnityEngine.LogType.Log, option, null, "{0}", $"[{level}] {message}");
            /*
            // Frame 0 = Write, Frame 1 = Log/Info/Warn/Error, Frame 2 = actual caller
            string caller = new StackFrame(2).GetMethod()?.DeclaringType?.Name ?? "?";
            Writer.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [{level}] [{caller}] {message}");
            */
        }
    }
}
