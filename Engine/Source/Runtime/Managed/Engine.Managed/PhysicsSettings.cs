using System;
using System.IO;
using System.Runtime.InteropServices;
using VspEngine.Serialization;

namespace VspEngine;

internal static class PhysicsSettings
{
	[StructLayout(LayoutKind.Sequential)]
	internal struct World
	{
		public float GravityX, GravityY, GravityZ;
		public uint Iterations, MaxSubsteps, MaxPairs, MaxContacts, Automatic;
		public float MaxStep, FixedStep, BounceSpeed, MinTangentSpeed, WakeSpeed, GroundedNormal;
		public float SleepSpeed, SleepAngularSpeed, SleepDelay, MinDirection;
	}

	[StructLayout(LayoutKind.Sequential)]
	internal struct Body
	{
		public float Mass, MinimumMass, GravityScale, LinearDrag, AngularDrag;
		public uint UseGravity;
	}

	[StructLayout(LayoutKind.Sequential)]
	internal struct Collider
	{
		public float HalfX, HalfY, HalfZ, Radius, Restitution, Friction;
	}

	internal static Body NewBody { get; private set; }
	internal static Collider NewCollider { get; private set; }

	internal static void Initialize()
	{
		if (!YamlReader.TryParse(File.ReadAllText(Path.Combine(Application.ExecutableDirectory, "Config", "physics.yaml")),
			out var root, out string error)) throw new InvalidDataException(error);

		string section = "world";
		YamlValue? Field(string key) => root.GetMember(section)?.GetMember(key);
		InvalidDataException Invalid(string key) => new($"Invalid or missing physics.yaml value {section}.{key}");
		float Number(string key, float min = 0, float max = float.MaxValue) =>
			Field(key)?.TryGetNumber(out float n) == true && n >= min && n <= max ? n : throw Invalid(key);
		uint Count(string key) =>
			Field(key)?.TryGetInteger(out int n) == true && n > 0 ? (uint)n : throw Invalid(key);
		uint Flag(string key) => Field(key)?.TryGetBoolean(out bool b) == true ? (b ? 1u : 0u) : throw Invalid(key);

		float maxStep = Number("maximumStep", float.Epsilon);
		var world = new World
		{
			GravityX = Number("gravityX", float.MinValue), GravityY = Number("gravityY", float.MinValue),
			GravityZ = Number("gravityZ", float.MinValue), Iterations = Count("solverIterations"),
			MaxSubsteps = Count("maxSubsteps"), MaxPairs = Count("maxPairs"), MaxContacts = Count("maxContacts"),
			Automatic = Flag("automatic"), MaxStep = maxStep, FixedStep = Number("fixedStep", 0, maxStep),
			BounceSpeed = Number("bounceSpeed"), MinTangentSpeed = Number("minTangentSpeed"),
			WakeSpeed = Number("wakeSpeed"), GroundedNormal = Number("groundedNormal", 0, 1),
			SleepSpeed = Number("sleepSpeed"), SleepAngularSpeed = Number("sleepAngularSpeed"),
			SleepDelay = Number("sleepDelay"), MinDirection = Number("minDirection", float.Epsilon)
		};
		section = "body";
		var body = new Body
		{
			Mass = Number("mass"), MinimumMass = Number("minimumMass"), GravityScale = Number("gravityScale"),
			UseGravity = Flag("useGravity"), LinearDrag = Number("linearDrag"), AngularDrag = Number("angularDrag")
		};
		if (body.Mass <= body.MinimumMass) throw Invalid("mass");
		section = "collider";
		NewCollider = new Collider
		{
			HalfX = Number("halfX", float.Epsilon), HalfY = Number("halfY", float.Epsilon),
			HalfZ = Number("halfZ", float.Epsilon), Radius = Number("radius", float.Epsilon),
			Restitution = Number("restitution", 0, 1), Friction = Number("friction", 0, 1)
		};
		NewBody = body;
		PhysicsImpl.VspPhysics_Configure(world);
	}
}
