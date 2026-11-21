using System;
using NukeCity.Tracks;
using NukeCity.Vehicles;
using UnityEngine;

namespace NukeCity.Race
{
    /// <summary>
    /// Times laps of a Track, and each street of the lap as a sector.
    ///
    /// The clock starts the first time the car crosses the start/finish line (a
    /// rolling start from the grid behind it). A lap only counts if the car has
    /// covered nearly all of it since the last crossing, so reversing over the
    /// line or cutting back doesn't score.
    ///
    /// A street (Track.streets) is timed from where the car drives into it to
    /// where it drives out into the next one. The time only counts if the car
    /// went in at the street's start, stayed on the circuit the whole way and
    /// wasn't reset. Otherwise the street reports no time. A street the car
    /// joined partway, like the one the grid is on, reports nothing at all.
    /// </summary>
    public class LapTimer : MonoBehaviour
    {
        /// <summary>m past the road's edge (the car's centre) that takes it off the circuit, so the street doesn't count.</summary>
        public const float OffRoad = 2f;

        /// <summary>A lap finished: its time, and whether it's the best.</summary>
        public event Action<float, bool> LapCompleted;
        /// <summary>
        /// A street finished: (street, time, delta, is best). Time is -1 if it
        /// didn't count; delta is against the best before this one, and 0 if
        /// there wasn't one.
        /// </summary>
        public event Action<int, float, float, bool> SectorCompleted;

        public Track track;
        public Vehicle car;

        [NonSerialized] public int lap;                 // laps finished
        [NonSerialized] public bool running;
        [NonSerialized] public double lapTime;     // double: a lap is 70,000 physics steps added up
        [NonSerialized] public float lastLap = -1f;
        [NonSerialized] public float bestLap = -1f;
        [NonSerialized] public int index = -1;          // nearest racing-line sample to the car
        [NonSerialized] public float progress;          // metres covered since the last crossing

        [NonSerialized] public int street = -1;         // the one of track.streets the car is on
        [NonSerialized] public double sectorTime;       // seconds on this street so far
        [NonSerialized] public bool sectorClean;        // in at its start, on the circuit since, no reset
        [NonSerialized] public float[] bestSectors = Array.Empty<float>();   // best time for each street, -1 until it has one

        bool _lost;
        bool _placed;            // FindCar was called: the car didn't drive to where it is now
        bool _fromStart;         // went into this street at its start
        float _sectorProgress;   // metres covered along it

        /// <summary>
        /// The car was moved (reset onto the track): find it again from scratch,
        /// as the usual search only looks near where it was. It wasn't driven
        /// there, so the street it's on doesn't count.
        /// </summary>
        public void FindCar()
        {
            _lost = true;
            _placed = true;
            sectorClean = false;
        }

        /// <summary>The sum of the best time on every street, once each has one; otherwise -1.</summary>
        public float IdealLap()
        {
            if (bestSectors.Length == 0)
                return -1f;
            float total = 0f;
            foreach (float t in bestSectors)
            {
                if (t < 0f)
                    return -1f;
                total += t;
            }
            return total;
        }

        void FixedUpdate()
        {
            if (track == null || car == null || !track.Built)
                return;
            double dt = Time.fixedDeltaTime;
            int i = track.Nearest(car.Body.position, _lost ? -1 : index);
            _lost = false;
            float moved = 0f;
            if (index >= 0)
            {
                moved = track.DistanceBetween(index, i);
                progress += moved;
                int n = track.Count;
                bool crossed = index > n * 0.9f && i < n * 0.1f && moved > 0f;
                if (crossed)
                {
                    if (!running)
                    {
                        running = true;
                        lapTime = 0f;
                    }
                    else if (progress > track.Length * 0.9f)
                    {
                        lap++;
                        lastLap = (float)lapTime;
                        bool isBest = bestLap < 0f || lastLap < bestLap;
                        if (isBest)
                            bestLap = lastLap;
                        LapCompleted?.Invoke((float)lapTime, isBest);
                        lapTime = 0f;
                    }
                    progress = 0f;
                }
            }
            TimeStreets(i, moved, dt);
            index = i;
            if (running)
                lapTime += dt;
        }

        /// <summary>Moves the street clock on a tick: the car is at sample i, `moved` metres further round the lap than last tick.</summary>
        void TimeStreets(int i, float moved, double dt)
        {
            int nStreets = track.streets.Count;
            if (nStreets == 0)
                return;
            if (bestSectors.Length != nStreets)
            {
                bestSectors = new float[nStreets];
                for (int k = 0; k < nStreets; k++)
                    bestSectors[k] = -1f;
            }
            int st = track.StreetAt(i);
            if (st != street)
            {
                // driven on into the next street, or put somewhere else by a
                // reset (which makes the one it left report no time)
                bool onward = street >= 0 && st == (street + 1) % nStreets && moved > 0f && !_placed;
                if (_fromStart && (onward || _placed))
                    FinishStreet();
                street = st;
                sectorTime = 0f;
                _sectorProgress = 0f;
                _fromStart = onward;
                sectorClean = onward;
            }
            _placed = false;
            if (Mathf.Abs(track.LateralOffset(car.Body.position, i)) > track.widths[i] * 0.5f + OffRoad)
                sectorClean = false;
            _sectorProgress += moved;
            sectorTime += dt;
        }

        void FinishStreet()
        {
            bool covered = _sectorProgress > track.StreetLength(street) * 0.9f;
            float t = sectorClean && covered ? (float)sectorTime : -1f;
            float best = bestSectors[street];
            float delta = t >= 0f && best >= 0f ? t - best : 0f;
            bool isBest = t >= 0f && (best < 0f || t < best);
            if (isBest)
                bestSectors[street] = t;
            SectorCompleted?.Invoke(street, t, delta, isBest);
        }

        /// <summary>Distance from the line along this lap, 0..length.</summary>
        public float DistanceIntoLap => index >= 0 ? track.distances[index] : 0f;

        public static string FormatTime(double t)
        {
            if (t < 0f)
                return "--:--.---";
            int minutes = (int)(t / 60.0);
            return $"{minutes}:{t - minutes * 60.0:00.000}";
        }
    }
}
