namespace NukeCity
{
    /// <summary>
    /// The physics layers, as set in Project Settings > Tags and Layers.
    /// The car's suspension rays only touch <see cref="World"/>; props (cones)
    /// are on their own layer so a car can knock them over but never drive on
    /// one.
    /// </summary>
    public static class Layers
    {
        public const int World = 6;
        public const int Vehicles = 7;
        public const int Props = 8;

        public const int WorldMask = 1 << World;
    }
}
