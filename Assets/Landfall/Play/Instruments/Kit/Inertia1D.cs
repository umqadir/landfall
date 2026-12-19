using System;

namespace Landfall.Play
{
    /// <summary>
    /// One-dimensional inertia for wheels, drums and sky drag. While dragging, feed the displacement each frame with
    /// <see cref="Drag"/> (the velocity is estimated with exponential smoothing). After <see cref="Release"/>,
    /// <see cref="Step"/> returns the coasting displacement per frame: velocity decays by viscous friction
    /// (<see cref="Friction"/>, 1/s) plus a constant deceleration (<see cref="Deceleration"/>, units/s^2), integrated
    /// in closed form, so the motion is identical at any frame rate and stops exactly at zero in finite time.
    /// Plain C#; units are whatever the caller uses (degrees, hours, metres).
    /// </summary>
    public sealed class Inertia1D
    {
        /// <summary>Viscous friction rate, 1/s (velocity falls by e every 1/Friction seconds).</summary>
        public double Friction { get; set; } = 2.5;

        /// <summary>Constant deceleration, units/s^2. Must be positive so the coast ends; tiny values are clamped.</summary>
        public double Deceleration { get; set; } = 1.0;

        /// <summary>Time constant of the drag-velocity estimate, seconds.</summary>
        public double SmoothingSeconds { get; set; } = 0.05;

        /// <summary>Speeds above this are clamped on release (units/s).</summary>
        public double MaxSpeed { get; set; } = double.PositiveInfinity;

        /// <summary>Release speeds below this do not coast (units/s).</summary>
        public double MinCoastSpeed { get; set; } = 0.0;

        public double Velocity { get; private set; }
        public bool IsDragging { get; private set; }
        public bool IsCoasting { get; private set; }

        public Inertia1D() { }

        public Inertia1D(double friction, double deceleration)
        {
            Friction = friction;
            Deceleration = deceleration;
        }

        /// <summary>Starts a drag: stops any coast and resets the velocity estimate.</summary>
        public void BeginDrag()
        {
            IsDragging = true;
            IsCoasting = false;
            Velocity = 0.0;
        }

        /// <summary>Feeds one frame of drag: the displacement the user produced and the frame time.</summary>
        public void Drag(double delta, double dt)
        {
            if (!IsDragging) BeginDrag();
            if (dt <= 0.0) return;
            double alpha = SmoothingSeconds > 0.0 ? 1.0 - Math.Exp(-dt / SmoothingSeconds) : 1.0;
            Velocity += (delta / dt - Velocity) * alpha;
        }

        /// <summary>Ends the drag and starts coasting with the estimated velocity.</summary>
        public void Release()
        {
            IsDragging = false;
            Velocity = Math.Max(-MaxSpeed, Math.Min(MaxSpeed, Velocity));
            IsCoasting = Math.Abs(Velocity) > Math.Max(MinCoastSpeed, 0.0) && Velocity != 0.0;
            if (!IsCoasting) Velocity = 0.0;
        }

        /// <summary>Starts coasting at a given velocity (no drag needed).</summary>
        public void Fling(double velocity)
        {
            IsDragging = false;
            Velocity = Math.Max(-MaxSpeed, Math.Min(MaxSpeed, velocity));
            IsCoasting = Velocity != 0.0;
        }

        /// <summary>Stops immediately.</summary>
        public void Stop()
        {
            IsDragging = IsCoasting = false;
            Velocity = 0.0;
        }

        /// <summary>Advances the coast by <paramref name="dt"/> seconds and returns the displacement to apply. Returns 0
        /// while dragging or at rest; the final step lands exactly where the motion stops and sets the velocity to 0.</summary>
        public double Step(double dt)
        {
            if (!IsCoasting || dt <= 0.0) return 0.0;
            double sign = Math.Sign(Velocity);
            double v0 = Math.Abs(Velocity);
            double k = Math.Max(Friction, 0.0);
            double c = Math.Max(Deceleration, 1e-9);
            double stopTime, x;
            if (k > 1e-9)
            {
                double b = c / k;
                stopTime = Math.Log((v0 + b) / b) / k;
                double t = Math.Min(dt, stopTime);
                double e = Math.Exp(-k * t);
                x = (v0 + b) * (1.0 - e) / k - b * t;
                Velocity = t >= stopTime ? 0.0 : sign * ((v0 + b) * e - b);
            }
            else
            {
                stopTime = v0 / c;
                double t = Math.Min(dt, stopTime);
                x = v0 * t - 0.5 * c * t * t;
                Velocity = t >= stopTime ? 0.0 : sign * (v0 - c * t);
            }
            if (dt >= stopTime)
            {
                Velocity = 0.0;
                IsCoasting = false;
            }
            return sign * x;
        }

        /// <summary>Total distance a coast at <paramref name="velocity"/> would travel before stopping.</summary>
        public double CoastDistance(double velocity)
        {
            double v0 = Math.Abs(velocity), k = Math.Max(Friction, 0.0), c = Math.Max(Deceleration, 1e-9);
            if (k <= 1e-9) return Math.Sign(velocity) * v0 * v0 / (2.0 * c);
            double b = c / k, T = Math.Log((v0 + b) / b) / k;
            return Math.Sign(velocity) * ((v0 + b) * (1.0 - Math.Exp(-k * T)) / k - b * T);
        }
    }
}
