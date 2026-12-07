using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using EchoVRAPI;

namespace Spark
{
	/// <summary>
	/// A broadcast-style "director" camera for Echo Arena. Unlike the game's own auto cam, it
	/// reads the whole play every frame: it leads the disc, leans toward whoever is involved,
	/// works out which goal is under attack, and picks between a chase shot behind the play,
	/// a goal-side shot when a score is threatened, and a wide shot for faceoffs and dead time.
	/// Positions are smoothed with a critically damped spring and shots are held for a minimum
	/// time so the camera never flickers between choices.
	/// </summary>
	public class AiDirectorCamera : CameraModule
	{
		private enum Shot { Wide, Chase, Goal }

		private const float GoalZ = 36f;
		private const float MinShotSeconds = 3f;

		private Shot shot = Shot.Wide;
		private DateTime shotSince = DateTime.MinValue;
		private float attackDir = 1f;
		private bool initialized;
		private Vector3 camPos, camVel, lookPos, lookVel, aimPos, aimVel;
		private float shotSide = -1f;
		private float fovDeg = 65f;
		private float fovVel, fovTarget = 65f, fovTargetVel;
		private const float MaxZoomSpeed = 25f; // degrees per second

		public AiDirectorCamera()
		{
			OnEnabled = () => initialized = false;
		}

		protected override Task Update(CameraTransform cameraTransform, float deltaTime)
		{
			Frame frame = Program.lastFrame;
			if (frame?.disc == null || frame.teams == null) return Task.CompletedTask;
			float dt = Math.Clamp(deltaTime, 0.001f, 0.1f);

			Vector3 disc = frame.disc.position.ToVector3();
			Vector3 discVel = frame.disc.velocity.ToVector3();
			float discSpeed = discVel.Length();

			// Players actually in the arena (not spectators, not in the spawn rooms).
			List<Player> players = frame.GetAllPlayers()
				.Where(p => p.team_color != Team.TeamColor.spectator && MathF.Abs(p.head.Position.Z) < 44f)
				.ToList();
			Player holder = players.FirstOrDefault(p => p.possession);

			// Which way is the play going? Blue attacks +z.
			if (holder != null)
				attackDir = holder.team_color == Team.TeamColor.blue ? 1f : -1f;
			else if (discSpeed > 4f && MathF.Abs(discVel.Z) > 2f)
				attackDir = MathF.Sign(discVel.Z);

			// Focus: lead the disc a little, and pull toward the holder.
			float lead = Math.Clamp(discSpeed * 0.04f, 0f, 0.45f);
			Vector3 focus = disc + discVel * lead;
			if (holder != null) focus = Vector3.Lerp(focus, holder.head.Position, 0.4f);
			focus = ClampArena(focus, 14f, -7f, 7f, 40f);

			// Weight in the nearest players so the frame includes the people involved.
			Vector3 centroid = focus;
			float wsum = 1f, spread = 0f;
			List<Vector3> framed = new List<Vector3> { disc, focus };
			foreach (Player p in players.OrderBy(p => Vector3.Distance(p.head.Position, focus)).Take(5))
			{
				float d = Vector3.Distance(p.head.Position, focus);
				if (d > 14f) continue;
				if (framed.Count < 6 && d < 10f) framed.Add(p.head.Position);
				float w = 1f / (1f + d * 0.3f);
				centroid += p.head.Position * w;
				wsum += w;
				spread = MathF.Max(spread, d);
			}
			centroid /= wsum;
			Vector3 target = Vector3.Lerp(focus, centroid, 0.3f);

			// Pick a shot.
			Vector3 goal = new Vector3(0, 0, GoalZ * attackDir);
			bool towardGoal = discVel.Z * attackDir > 3f || holder != null;
			bool playing = frame.game_status == "playing";
			Shot desired = Shot.Chase;
			if (!playing) desired = Shot.Wide;
			else if (Vector3.Distance(goal, disc) < (shot == Shot.Goal ? 21f : 15f) && (towardGoal || shot == Shot.Goal)) desired = Shot.Goal;
			else if (discSpeed < 1.5f && holder == null && MathF.Abs(disc.Z) < 3f) desired = Shot.Wide;

			DateTime now = DateTime.UtcNow;
			double held = (now - shotSince).TotalSeconds;
			bool urgent = (desired == Shot.Goal && held > 1.0) || (desired == Shot.Wide && !playing);
			if (desired != shot && (urgent || held > MinShotSeconds))
			{
				shot = desired;
				shotSince = now;
				// Choose the side once per shot so it never flips mid-shot.
				if (shot == Shot.Goal) shotSide = -(MathF.Abs(disc.X) > 0.5f ? MathF.Sign(disc.X) : 1f);
				else if (shot == Shot.Wide) shotSide = initialized && camPos.X > 0 ? 1f : -1f;
			}

			Vector3 want;
			float smooth, minFov, maxFov;
			switch (shot)
			{
				case Shot.Chase:
				{
					float dist = Math.Clamp(7f + spread * 0.5f, 7f, 14f);
					// Sit toward the middle of the arena so the side walls don't block the view.
					// Continuous in X so the camera never jumps when the play crosses the center line.
					float side = -Math.Clamp(target.X / 4f, -1f, 1f) * 3f;
					want = new Vector3(target.X + side, target.Y + 2f + dist * 0.18f, target.Z - attackDir * dist);
					smooth = 1.0f;
					minFov = 40f; maxFov = 80f;
					break;
				}
				case Shot.Goal:
				{
					want = new Vector3(shotSide * 9f, 3f, attackDir * 31f);
					smooth = 1.2f;
					minFov = 35f; maxFov = 75f;
					break;
				}
				default:
				{
					want = new Vector3(shotSide * 13f, 6f, Math.Clamp(target.Z * 0.6f, -20f, 20f));
					smooth = 1.6f;
					minFov = 55f; maxFov = 85f;
					// Wide shots frame everyone on the field.
					framed.AddRange(players.Select(p => p.head.Position));
					break;
				}
			}

			want = new Vector3(Math.Clamp(want.X, -14.5f, 14.5f), Math.Clamp(want.Y, -6.5f, 7.5f), Math.Clamp(want.Z, -40f, 40f));

			if (!initialized)
			{
				camPos = want;
				lookPos = aimPos = target;
				camVel = lookVel = aimVel = Vector3.Zero;
				fovDeg = fovTarget = maxFov;
				fovVel = fovTargetVel = 0f;
				initialized = true;
			}

			// The game's data only updates ~30x/s, so filter the raw target before aiming at it.
			aimPos = SmoothDamp(aimPos, target, ref aimVel, 0.35f, dt);
			camPos = SmoothDamp(camPos, want, ref camVel, smooth, dt);
			lookPos = SmoothDamp(lookPos, aimPos, ref lookVel, 0.4f, dt);
			Vector3 forward = lookPos - camPos;
			if (forward.LengthSquared() < 0.25f) forward = new Vector3(0, 0, attackDir);

			// FOV: the narrowest view that still fits the disc and the involved players in a 16:9
			// frame from where the camera actually is, plus margin. Widen quickly so the action
			// never leaves the frame, tighten slowly so it doesn't pump.
			float rawFov = Math.Clamp(FramingFov(camPos, forward, framed) * FramingMargin, minFov, maxFov);
			// Filter the target first (players drift in and out of the framed group), then ease
			// toward it with a speed cap so zooms read as deliberate, not as pumping.
			fovTarget = SmoothDamp(fovTarget, rawFov, ref fovTargetVel, rawFov > fovTarget ? 0.4f : 1.2f, dt);
			float before = fovDeg;
			fovDeg = SmoothDamp(fovDeg, fovTarget, ref fovVel, fovTarget > fovDeg ? 0.6f : 1.5f, dt);
			float maxStep = MaxZoomSpeed * dt;
			fovDeg = Math.Clamp(fovDeg, before - maxStep, before + maxStep);

			cameraTransform.Position = camPos;
			cameraTransform.Rotation = CameraWriteController.QuaternionLookRotation(forward, Vector3.UnitY);
			cameraTransform.fovy = fovDeg * CameraWriteController.Deg2Rad;

			return Task.CompletedTask;
		}

		private const float Aspect = 16f / 9f;
		private const float FramingMargin = 1.3f;

		/// <summary>Vertical FOV (degrees) needed to keep every point inside the frame.</summary>
		private static float FramingFov(Vector3 cam, Vector3 forward, List<Vector3> points)
		{
			Vector3 f = Vector3.Normalize(forward);
			Vector3 r = Vector3.Cross(Vector3.UnitY, f);
			if (r.LengthSquared() < 1e-6f) r = Vector3.UnitX;
			r = Vector3.Normalize(r);
			Vector3 u = Vector3.Cross(f, r);

			float needTan = 0f; // tan(half vertical fov)
			foreach (Vector3 p in points)
			{
				Vector3 d = p - cam;
				float z = Vector3.Dot(d, f);
				if (z < 3f) continue; // behind or right next to the camera: widening can't fix it, it just pumps
				float tx = MathF.Abs(Vector3.Dot(d, r)) / z / Aspect; // horizontal → vertical equivalent
				float ty = MathF.Abs(Vector3.Dot(d, u)) / z;
				needTan = MathF.Max(needTan, MathF.Max(tx, ty));
			}

			return 2f * MathF.Atan(needTan) * CameraWriteController.Rad2Deg;
		}

		private static float SmoothDamp(float current, float target, ref float velocity, float smoothTime, float dt)
		{
			float omega = 2f / MathF.Max(0.01f, smoothTime);
			float x = omega * dt;
			float exp = 1f / (1f + x + 0.48f * x * x + 0.235f * x * x * x);
			float change = current - target;
			float temp = (velocity + omega * change) * dt;
			velocity = (velocity - omega * temp) * exp;
			return target + (change + temp) * exp;
		}

		private static Vector3 ClampArena(Vector3 v, float x, float yMin, float yMax, float z) =>
			new Vector3(Math.Clamp(v.X, -x, x), Math.Clamp(v.Y, yMin, yMax), Math.Clamp(v.Z, -z, z));

		/// <summary>Critically damped spring, same as Unity's SmoothDamp.</summary>
		private static Vector3 SmoothDamp(Vector3 current, Vector3 target, ref Vector3 velocity, float smoothTime, float dt)
		{
			float omega = 2f / MathF.Max(0.01f, smoothTime);
			float x = omega * dt;
			float exp = 1f / (1f + x + 0.48f * x * x + 0.235f * x * x * x);
			Vector3 change = current - target;
			Vector3 temp = (velocity + omega * change) * dt;
			velocity = (velocity - omega * temp) * exp;
			return target + (change + temp) * exp;
		}
	}
}
