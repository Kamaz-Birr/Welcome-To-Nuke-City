using System;
using NukeCity.Input;
using UnityEngine;

namespace NukeCity.App
{
    /// <summary>
    /// Alt+Enter switches between exclusive fullscreen (what the game starts
    /// in, at the monitor's own resolution) and a window.
    ///
    /// The first time, the window opens at the largest standard 16:9 size that
    /// fits comfortably on the screen (2560x1440 on a 4K monitor), centred. If
    /// you move or resize it, going fullscreen and back puts it where you left
    /// it. Unity's own Alt+Enter is turned off in the Player settings so the two
    /// don't both fire.
    /// </summary>
    public class ScreenMode : MonoBehaviour
    {
        static readonly Vector2Int[] WindowSizes =
        {
            new Vector2Int(2560, 1440), new Vector2Int(1920, 1080), new Vector2Int(1600, 900), new Vector2Int(1280, 720),
        };
        /// <summary>Room kept free for the title bar and borders when picking a size.</summary>
        static readonly Vector2Int FrameAllowance = new Vector2Int(32, 96);

        public static ScreenMode Instance { get; private set; }
        public static event Action<bool> Changed;

        Vector2Int _lastWindowSize;
        Vector2Int _lastWindowPosition;
        bool _hasLastWindow;

        /// <summary>Statics outlive a Play session (see DrivingActions.ResetStatics).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Instance = null;
            Changed = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Spawn()
        {
            if (Instance != null || Application.isEditor)
                return;
            var go = new GameObject("ScreenMode");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<ScreenMode>();
        }

        public static bool IsFullscreen =>
            Screen.fullScreenMode == FullScreenMode.ExclusiveFullScreen || Screen.fullScreenMode == FullScreenMode.FullScreenWindow;

        void Update()
        {
            if (DrivingActions.ToggleFullscreen.WasPressedThisFrame())
                Toggle();
        }

        public void Toggle()
        {
            if (IsFullscreen)
                GoWindowed();
            else
                GoFullscreen();
        }

        public void GoFullscreen()
        {
            if (!IsFullscreen)
            {
                _lastWindowSize = new Vector2Int(Screen.width, Screen.height);
                _lastWindowPosition = Screen.mainWindowPosition;
                _hasLastWindow = true;
            }
            Resolution native = Screen.mainWindowDisplayInfo.width > 0
                ? new Resolution { width = Screen.mainWindowDisplayInfo.width, height = Screen.mainWindowDisplayInfo.height }
                : Screen.currentResolution;
            Screen.SetResolution(native.width, native.height, FullScreenMode.ExclusiveFullScreen);
            Changed?.Invoke(true);
        }

        /// <summary>Back to the last window, or a size that fits the first time.</summary>
        public void GoWindowed()
        {
            DisplayInfo display = Screen.mainWindowDisplayInfo;
            Vector2Int size = _hasLastWindow ? _lastWindowSize : FittingSize(display);
            Screen.SetResolution(size.x, size.y, FullScreenMode.Windowed);
            Vector2Int position = _hasLastWindow
                ? _lastWindowPosition
                : new Vector2Int((display.width - size.x) / 2, (display.height - size.y) / 2);
            Screen.MoveMainWindowTo(display, position);
            Changed?.Invoke(false);
        }

        static Vector2Int FittingSize(DisplayInfo display)
        {
            int roomX = display.workArea.width - FrameAllowance.x;
            int roomY = display.workArea.height - FrameAllowance.y;
            foreach (var candidate in WindowSizes)
                if (candidate.x <= roomX && candidate.y <= roomY)
                    return candidate;
            return WindowSizes[WindowSizes.Length - 1];
        }
    }
}
