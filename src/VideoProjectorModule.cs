using System.Runtime.CompilerServices;
using Stride.Core.Diagnostics;
using Stride.Core.Reflection;

namespace VL.Stride.VideoProjector.Rendering
{
    /// <summary>
    /// Makes this assembly known to Stride.
    /// Stride resolves the processor of ProjectorLightRenderers ([DefaultEntityComponentRenderer]) through its AssemblyRegistry.
    /// Stride's build tools register an assembly there automatically, but this project doesn't use them, so the
    /// registration happens here. Without it the processor is never created and projector lights stay dark.
    /// </summary>
    internal static class VideoProjectorModule
    {
        public const string Category = "VL.Stride.VideoProjector";

        public static readonly Logger Log = GlobalLogger.GetLogger(Category);

        private static readonly object registrationLock = new();
        private static bool registered;

#pragma warning disable CA2255 // Intended: the assembly must be known to Stride before any of its components reach a scene.
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void Initialize() => EnsureRegistered();

        public static void EnsureRegistered()
        {
            lock (registrationLock)
            {
                if (registered)
                    return;
                registered = true;
            }

            // Re-registering after a hot reload replaces the entry, because Stride keys it by assembly name.
            AssemblyRegistry.Register(typeof(VideoProjectorModule).Assembly, new[] { Category });
            Trace("Assembly registered in Stride's AssemblyRegistry.");
        }

        private static readonly string traceFile = System.Environment.GetEnvironmentVariable("VL_VIDEOPROJECTOR_TRACE");
        private static readonly object traceLock = new();

        /// <summary>
        /// Diagnostics: set the environment variable VL_VIDEOPROJECTOR_TRACE to a file path to get a trace of what the renderers do.
        /// </summary>
        public static void Trace(string message)
        {
            if (string.IsNullOrEmpty(traceFile))
                return;
            lock (traceLock)
                System.IO.File.AppendAllText(traceFile, $"{System.DateTime.Now:HH:mm:ss.fff} {message}{System.Environment.NewLine}");
        }

        public static bool IsTracing => !string.IsNullOrEmpty(traceFile);
    }
}
