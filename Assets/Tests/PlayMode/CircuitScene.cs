using System.Collections;
using NukeCity.Race;
using NukeCity.Tracks;
using NukeCity.UI;
using NukeCity.Vehicles;
using UnityEngine;
using UnityEngine.SceneManagement;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace NukeCity.Tests
{
    /// <summary>
    /// The Lagos Island scene, loaded for a test without the city (only the
    /// road, barriers and barricades), with its camera off so the physics runs
    /// as fast as it can.
    /// </summary>
    public class CircuitScene
    {
        public const string Path = "Assets/Scenes/LagosIsland.unity";

        public Scene scene;
        public Track track;
        public Vehicle car;
        public LapTimer timer;
        public Circuit circuit;
        public Minimap minimap;
        public RaceHud raceHud;

        public IEnumerator Load()
        {
            Track.SkipScenery = true;
#if UNITY_EDITOR
            AsyncOperation op = EditorSceneManager.LoadSceneAsyncInPlayMode(Path, new LoadSceneParameters(LoadSceneMode.Additive));
            while (!op.isDone)
                yield return null;
#endif
            scene = SceneManager.GetSceneByPath(Path);
            SceneManager.SetActiveScene(scene);
            yield return null;   // Start has run: the car is on the grid
            yield return new WaitForFixedUpdate();
            track = Object.FindAnyObjectByType<Track>();
            car = Object.FindAnyObjectByType<Vehicle>();
            timer = Object.FindAnyObjectByType<LapTimer>();
            circuit = Object.FindAnyObjectByType<Circuit>();
            minimap = Object.FindAnyObjectByType<Minimap>();
            raceHud = Object.FindAnyObjectByType<RaceHud>();
            foreach (var cam in Object.FindObjectsByType<Camera>())
                cam.enabled = false;
        }

        public IEnumerator Unload()
        {
            Track.SkipScenery = false;
            if (scene.IsValid() && scene.isLoaded)
            {
                AsyncOperation op = SceneManager.UnloadSceneAsync(scene);
                while (op != null && !op.isDone)
                    yield return null;
            }
        }

        /// <summary>Puts the car down at a pose, still, with the brake on.</summary>
        public void Drop(Vector3 at, Quaternion rotation)
        {
            car.throttleInput = 0f;
            car.brakeInput = 1f;
            car.handbrakeInput = 0f;
            car.steerInput = 0f;
            Place(at, rotation);
        }

        public void Place(Vector3 at, Quaternion rotation)
        {
            car.Body.position = at;
            car.Body.rotation = rotation;
            car.transform.SetPositionAndRotation(at, rotation);
            car.Body.linearVelocity = Vector3.zero;
            car.Body.angularVelocity = Vector3.zero;
        }

        public static float TiltDeg(Vehicle car)
        {
            return Vector3.Angle(car.Body.rotation * Vector3.up, Vector3.up);
        }
    }
}
