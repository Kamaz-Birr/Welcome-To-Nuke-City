using System;
using System.Globalization;
using UnityEngine;

namespace NukeCity.Race
{
    public enum RaceMode
    {
        /// <summary>Drive on your own: lap and sector times, the city open behind its barricades.</summary>
        FreeDrive,
        /// <summary>A race from the grid against AI drivers.</summary>
        Race,
        /// <summary>Alone on the circuit against the clock: best lap and sector times.</summary>
        TimeTrial,
    }

    /// <summary>
    /// What the menu chose for the race scene to set up: the mode, the circuit,
    /// the laps and how many opponents. Unset (playing the scene straight from
    /// the Editor, or the tests), the scene drives freely on the circuit it was
    /// saved with.
    ///
    /// A built player also takes these from its command line:
    ///   --race, --time-trial        the mode (free drive otherwise)
    ///   --circuit=ObalendeLoop      a circuit id from the catalog
    ///   --car=OkadaR9               a car id from the car catalog
    ///   --laps=2  --opponents=5
    /// </summary>
    public static class RaceSetup
    {
        public const int MaxOpponents = 7;

        public static RaceMode Mode = RaceMode.FreeDrive;
        /// <summary>Catalog id of the circuit; null keeps the scene's own.</summary>
        public static string CircuitId;
        /// <summary>Car catalog id of the player's car; null keeps the scene's own.</summary>
        public static string CarId;
        /// <summary>Laps in a race; 0 takes the circuit's own number.</summary>
        public static int Laps;
        public static int Opponents = 5;

        static bool _fromCommandLine;

        /// <summary>
        /// True once, if the command line asked for a mode or a circuit: the title
        /// screen goes straight into it. Quitting back to the menu stays there.
        /// </summary>
        public static bool TakeCommandLineStart()
        {
            bool go = _fromCommandLine;
            _fromCommandLine = false;
            return go;
        }

        /// <summary>Statics outlive a Play session (see DrivingActions.ResetStatics).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Mode = RaceMode.FreeDrive;
            CircuitId = null;
            CarId = null;
            Laps = 0;
            Opponents = 5;
            _fromCommandLine = false;
            ReadCommandLine();
        }

        static void ReadCommandLine()
        {
            foreach (string arg in Environment.GetCommandLineArgs())
            {
                if (arg == "--race")
                {
                    Mode = RaceMode.Race;
                    _fromCommandLine = true;
                }
                else if (arg == "--time-trial")
                {
                    Mode = RaceMode.TimeTrial;
                    _fromCommandLine = true;
                }
                else if (arg.StartsWith("--circuit="))
                {
                    CircuitId = arg.Substring("--circuit=".Length);
                    _fromCommandLine = true;
                }
                else if (arg.StartsWith("--car="))
                {
                    CarId = arg.Substring("--car=".Length);
                }
                else if (arg.StartsWith("--laps=") && int.TryParse(arg.Substring(7), NumberStyles.Integer, CultureInfo.InvariantCulture, out int laps))
                    Laps = Mathf.Max(1, laps);
                else if (arg.StartsWith("--opponents=") && int.TryParse(arg.Substring(12), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
                    Opponents = Mathf.Clamp(n, 0, MaxOpponents);
            }
        }
    }
}
