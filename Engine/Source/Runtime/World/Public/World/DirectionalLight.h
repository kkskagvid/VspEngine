#pragma once

#include "Core/Core.h"
#include "Core/Defines.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// DirectionalLightState
	// -------------------------------------------------------------------------
	// The PAYLOAD of a directional light: the direction the light TRAVELS, its
	// colour, its intensity and whether it is the scene's main light.
	//
	// WHAT A DIRECTIONAL LIGHT IS, as this data says it:
	//
	//   * every ray has the SAME direction, so there is one direction and no
	//     ray origin - which is why no position is stored here at all;
	//   * nothing attenuates with distance, so there is no range, no falloff and
	//     no distance in the maths below;
	//   * it illuminates the whole scene, so there is no bounds test either.
	//
	// The light follows the rotation of the game object it belongs to when
	// m_bUseTransformRotation is true (aiming the sun by turning the object), and
	// otherwise uses the stored direction exactly as it was set.
	//
	// The struct is plain data with clamped setters: nothing here throws, nothing
	// allocates and no setter can leave a direction that is not a unit vector.
	// -------------------------------------------------------------------------
	struct RUNTIME_API DirectionalLightState
	{
		// -------- Direction the light TRAVELS --------
		// Always a unit vector after any setter. The default points straight down,
		// which is the sun at noon.
		void SetDirection(float fDirectionX, float fDirectionY, float fDirectionZ);
		void GetDirection(float& outDirectionX, float& outDirectionY, float& outDirectionZ) const;

		// True when the light is aimed by the rotation of its owner.
		bool IsUsingTransformRotation() const { return m_bUseTransformRotation; }
		void SetUseTransformRotation(bool bUseTransformRotation) { m_bUseTransformRotation = bUseTransformRotation; }

		// -------- Colour and intensity --------
		// Linear RGB, each component held to [0, 1]; intensity is held to >= 0.
		void SetColor(float fColorRed, float fColorGreen, float fColorBlue);
		void GetColor(float& outColorRed, float& outColorGreen, float& outColorBlue) const;

		float GetIntensity() const { return m_fIntensity; }
		void SetIntensity(float fIntensity);

		// -------- The scene's main light --------
		// A scene has AT MOST ONE main directional light: the sun a frame is lit
		// by. Selecting one is the scene's business (Classes/Scene), which is what
		// clears the flag on the previous one; this is only the payload.
		bool IsMainLight() const { return m_bIsMainLight; }
		void SetMainLight(bool bIsMainLight) { m_bIsMainLight = bIsMainLight; }

		// -------- What a frame is lit by --------
		// The direction the light travels in world space: the owner's world forward
		// when the light follows its object and that forward is known, otherwise the
		// stored direction. Returns false when neither is a usable direction, and
		// then leaves the outputs at the stored direction.
		bool ResolveWorldDirection(
			bool bHasOwnerForward,
			float fOwnerForwardX,
			float fOwnerForwardY,
			float fOwnerForwardZ,
			float& outDirectionX,
			float& outDirectionY,
			float& outDirectionZ) const;

		// The frame light this state describes: the world direction, the linear RGB
		// colour and the intensity, exactly as the engine's VspLighting block reads
		// them. Returns false - with the outputs zeroed - when the light cannot
		// contribute (an intensity of zero or less).
		//
		// NOTHING ABOUT THE OWNER'S POSITION IS AN INPUT, which is the contract this
		// signature states: moving a directional light changes nothing about what it
		// illuminates.
		bool ResolveFrameLight(
			bool bHasOwnerForward,
			float fOwnerForwardX,
			float fOwnerForwardY,
			float fOwnerForwardZ,
			float& outDirectionX,
			float& outDirectionY,
			float& outDirectionZ,
			float& outColorRed,
			float& outColorGreen,
			float& outColorBlue,
			float& outIntensity) const;

	private:
		float m_fDirectionX = 0.0f;
		float m_fDirectionY = -1.0f;
		float m_fDirectionZ = 0.0f;
		float m_fColorRed = 1.0f;
		float m_fColorGreen = 1.0f;
		float m_fColorBlue = 1.0f;
		float m_fIntensity = 1.0f;
		bool m_bUseTransformRotation = true;
		bool m_bIsMainLight = false;
	};

	// The direction a game object's world matrix points along: the negated third
	// column of a column-major world matrix (the engine's forward is local -Z),
	// normalized. Returns false when the matrix has no usable third column, and
	// REPORTS the reason - which is why the arithmetic below is separate: a caller
	// that only wants the answer (a self-test proving the rule) uses that one.
	bool ResolveForwardFromWorldMatrix(const float* pWorldMatrix16, float& outForwardX, float& outForwardY, float& outForwardZ);

	// Normalizes a direction; returns false (and leaves the outputs alone) for a
	// zero-length or non-finite vector, with the reason logged.
	bool NormalizeDirection(float fDirectionX, float fDirectionY, float fDirectionZ, float& outDirectionX, float& outDirectionY, float& outDirectionZ);

	// The ARITHMETIC of the two above, without a word to the log: the rule they
	// apply, so a caller that asks "is this a direction?" is not forced to write a
	// line into the log to find out.
	bool TryNormalizeDirection(float fDirectionX, float fDirectionY, float fDirectionZ, float& outDirectionX, float& outDirectionY, float& outDirectionZ);
	bool TryResolveForwardFromWorldMatrix(const float* pWorldMatrix16, float& outForwardX, float& outForwardY, float& outForwardZ);

	// Answers the arithmetic of a directional light - one direction for every ray,
	// no attenuation with distance, no dependence on where the light stands - with
	// one PASS/FAIL line per check plus a summary. No device, no scene, no files.
	// Returns the number of FAILED checks, or -1 when the report did not fit.
	int32 RunDirectionalLightSelfTest(char* pOutUtf8, int32 nCapacityBytes);
}
