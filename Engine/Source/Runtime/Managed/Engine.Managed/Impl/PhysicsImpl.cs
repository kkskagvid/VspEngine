using System;
using System.Runtime.InteropServices;

namespace VspEngine
{
	/// <summary>
	/// PHYSICS (the world, the bodies and the colliders), as the managed side calls it.
	///
	/// ONE MODULE PER FILE, NAMED AFTER THE FILE: this class is the whole INTEROP
	/// SURFACE of the feature, read in one place instead of looked up in a list
	/// hundreds of entries long. A caller names the MODULE - <c>PhysicsImpl.Vsp...</c> -
	/// rather than the one class every feature of the engine used to declare into.
	/// Each declaration mirrors ONE native export
	/// (<c>Interop/&lt;Feature&gt;Export.cpp</c>, part of the script backend's C ABI) with the same name and the same
	/// argument order; nothing is computed here and nothing is cached.
	/// </summary>
	internal static class PhysicsImpl
	{
		/// <summary>
		/// The native library every declaration below binds to. Each module names it
		/// itself, so a module is read - and compiled - on its own.
		/// </summary>

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspPhysics_Configure(in PhysicsSettings.World settings);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspRigidbody_Create(uint gameObjectHandle, in PhysicsSettings.Body settings);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspRigidbody_Destroy(uint rigidbodyHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspRigidbody_GetGameObject(uint rigidbodyHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspRigidbody_GetMass(uint rigidbodyHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRigidbody_SetMass(uint rigidbodyHandle, float mass);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspRigidbody_GetInverseMass(uint rigidbodyHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspRigidbody_IsKinematic(uint rigidbodyHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRigidbody_SetKinematic(uint rigidbodyHandle, int isKinematic);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspRigidbody_GetUseGravity(uint rigidbodyHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRigidbody_SetUseGravity(uint rigidbodyHandle, int useGravity);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspRigidbody_GetGravityScale(uint rigidbodyHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRigidbody_SetGravityScale(uint rigidbodyHandle, float gravityScale);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRigidbody_GetVelocity(uint rigidbodyHandle, [Out] float[] outXyz);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRigidbody_SetVelocity(uint rigidbodyHandle, float velocityX, float velocityY, float velocityZ);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRigidbody_GetAngularVelocity(uint rigidbodyHandle, [Out] float[] outXyz);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRigidbody_SetAngularVelocity(uint rigidbodyHandle, float velocityX, float velocityY, float velocityZ);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspRigidbody_GetFreezeRotation(uint rigidbodyHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRigidbody_SetFreezeRotation(uint rigidbodyHandle, int freezeRotation);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspRigidbody_GetLinearDrag(uint rigidbodyHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRigidbody_SetLinearDrag(uint rigidbodyHandle, float linearDrag);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspRigidbody_GetAngularDrag(uint rigidbodyHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRigidbody_SetAngularDrag(uint rigidbodyHandle, float angularDrag);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRigidbody_AddForce(uint rigidbodyHandle, float forceX, float forceY, float forceZ);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRigidbody_AddImpulse(uint rigidbodyHandle, float impulseX, float impulseY, float impulseZ);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspRigidbody_IsSleeping(uint rigidbodyHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspRigidbody_IsGrounded(uint rigidbodyHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRigidbody_Wake(uint rigidbodyHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRigidbody_Sleep(uint rigidbodyHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspCollider_Create(uint gameObjectHandle, in PhysicsSettings.Collider settings);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspCollider_Destroy(uint colliderHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspCollider_GetGameObject(uint colliderHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspCollider_GetShape(uint colliderHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCollider_SetShape(uint colliderHandle, int shape);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCollider_GetBoxHalfExtents(uint colliderHandle, [Out] float[] outXyz);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCollider_SetBoxHalfExtents(uint colliderHandle, float halfExtentX, float halfExtentY, float halfExtentZ);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspCollider_GetSphereRadius(uint colliderHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCollider_SetSphereRadius(uint colliderHandle, float radius);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspCollider_SetMesh(uint colliderHandle, [In] float[] localPositionsXyz, uint vertexCount, [In] uint[] localIndices, uint indexCount);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspCollider_CopyMesh(uint handle, [Out] System.Numerics.Vector3[] vertices,
			uint vertexCount, [Out] uint[] indices, uint indexCount);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspCollider_GetMeshVertexCount(uint colliderHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspCollider_GetMeshTriangleCount(uint colliderHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCollider_GetCenter(uint colliderHandle, [Out] float[] outXyz);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCollider_SetCenter(uint colliderHandle, float centerX, float centerY, float centerZ);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspCollider_GetRestitution(uint colliderHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCollider_SetRestitution(uint colliderHandle, float restitution);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspCollider_GetFriction(uint colliderHandle);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCollider_SetFriction(uint colliderHandle, float friction);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCollider_GetWorldCenter(uint colliderHandle, [Out] float[] outXyz);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspCollider_GetWorldBounds(uint colliderHandle, [Out] float[] outMinimumXyz, [Out] float[] outMaximumXyz);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspPhysics_Step(float deltaTime);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspPhysics_GetFixedTimeStep();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspPhysics_SetFixedTimeStep(float fixedTimeStepSeconds);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspPhysics_GetLastFrameStepCount();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspPhysics_GetDroppedStepCount();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern float VspPhysics_GetAccumulatedTime();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspPhysics_GetGravity([Out] float[] outXyz);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspPhysics_SetGravity(float gravityX, float gravityY, float gravityZ);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspPhysics_GetAutoSimulation();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspPhysics_SetAutoSimulation(int autoSimulationEnabled);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspPhysics_GetSolverIterationCount();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspPhysics_SetSolverIterationCount(uint solverIterationCount);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspPhysics_GetContactCount();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspPhysics_GetContact(uint contactIndex, [Out] uint[] outHandles2, [Out] float[] outValues7);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspPhysics_GetStats([Out] uint[] outValues6);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspPhysics_Raycast(
			float originX, float originY, float originZ,
			float directionX, float directionY, float directionZ,
			float maximumDistance,
			uint ignoredGameObjectHandle,
			[Out] float[] outValues7);
	}
}