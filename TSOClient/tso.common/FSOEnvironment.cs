using System.Threading;

namespace FSO.Common
{
    public static class FSOEnvironment
    {
        public static Thread GameThread;

        public static string ContentDir = "Content/";
        public static string UserDir = "Content/";
        public static string GFXContentDir = "Content/OGL";
        public static bool DirectX = false;
        public static bool Linux = false;
        public static bool UseMRT = true;
        /// <summary>
        /// True if system does not support gl_FragDepth (eg. iOS). Uses alternate pipeline that abuses stencil buffer.
        /// </summary>
        public static bool SoftwareDepth = false;
        public static int GLVer = 3;
        public static float UIZoomFactor = 1f;
        public static float DPIScaleFactor = 1;
        /// <summary>
        /// Layout scale for the UI: one UI unit covers this many window pixels. Kept separate from
        /// DPIScaleFactor because that value is also used to convert window coordinates into world
        /// coordinates for picking - mixing the two made the pointer drift away from the cursor.
        /// </summary>
        public static float UIScale = 1;
        /// <summary>
        /// Extra supersampling applied to the whole scene on high-density displays: the backbuffer is
        /// this many device pixels per UI point, so UI elements keep their point size (and text stays
        /// crisp) instead of being upscaled by the compositor.
        /// </summary>
        public static float RenderScaleFactor = 1;
        public static bool SoftwareKeyboard = false;
        public static bool NoSound = false;
        public static int RefreshRate = 60;

        /// <summary>
        /// True if 3D features are enabled (like smooth rotation + zoom). Loads some content with mipmaps and other things.
        /// Used to mean "3d camera" as well, though that has been moved to configuration and world state.
        /// </summary>
        public static bool Enable3D;
        public static bool EnableNPOTMip = true;
        public static bool TexCompress = true;
        public static bool TexCompressSupport = true;
        public static bool MSAASupport = true;

        public static string Args = "";
    }
}
