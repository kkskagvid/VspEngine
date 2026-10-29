#pragma once

#include "Core/Core.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Time
	// -------------------------------------------------------------------------
	// The engine's clock: the one place that turns "how long the last frame
	// took" into the values the engine, the render pipeline and the scripts
	// read.
	//
	// The class owns the POLICY, never the platform. Measuring a frame is the
	// host's job (Common/PlatformMisc's HighResolutionTimer today, whatever the
	// platform provides tomorrow); AdvanceFrame() takes those raw seconds and
	// applies
	//
	//   * the frame-step mode - the measured wall clock, or a fixed step, which
	//     is what makes an automated run reproducible on any machine,
	//   * the time scale a game slows down, speeds up or pauses with,
	//   * the clamp that keeps a stall (a breakpoint, a modal dialog, a resize)
	//     from making the simulation jump,
	//
	// and publishes delta time, elapsed time, the frame count and a smoothed
	// frame rate. Nothing here is platform specific and nothing throws: an
	// input the clock cannot use is clamped, never rejected.
	//
	// Everything reads the SAME instance (Time::Get()): the managed facade
	// (VspEngine.Time), the native diagnostics and the render pipeline, so two
	// parts of the engine can never disagree about when "now" is.
	// -------------------------------------------------------------------------
	class RUNTIME_API Time
	{
	public:
		// Longest frame the clock accepts by default, in seconds.
		static constexpr float k_fDefaultMaximumDeltaSeconds = 0.1f;

		// The process-wide clock.
		static Time& Get();

		// -------- The frame --------
		// Advances the clock by one frame. fUnscaledDeltaSeconds is the raw
		// frame duration the host measured; it is ignored while a fixed step is
		// configured. A value the clock cannot use (negative, NaN) counts as 0,
		// and one longer than the maximum is clamped to it.
		void AdvanceFrame(float fUnscaledDeltaSeconds);

		// Forgets everything the clock accumulated (elapsed time, frame count,
		// frame rate) and keeps the configured policy.
		void ResetFrameClock();

		// -------- What the clock reads --------
		// Seconds since the previous frame, with the time scale applied.
		float GetDeltaTime() const { return m_fDeltaTime; }

		// Seconds the previous frame really took: the unscaled step, even while
		// a fixed step drives GetDeltaTime.
		float GetUnscaledDeltaTime() const { return m_fUnscaledDeltaTime; }

		// Seconds of engine time since the clock started (time scale applied).
		float GetElapsedTime() const { return m_fElapsedTime; }

		// Seconds of real time since the clock started.
		float GetUnscaledElapsedTime() const { return m_fUnscaledElapsedTime; }

		// Frames advanced so far.
		uint64 GetFrameCount() const { return m_nFrameCount; }

		// -------- The fixed clock --------
		// The simulation advances in FIXED steps, and its clock is not the frame
		// clock: a frame that took 33 ms runs two 16.6 ms steps and a frame that
		// took 8 ms runs one, so "how much time has the simulation run" is not
		// "how much time has the machine drawn". That is what this half of the
		// class answers.
		//
		// The STEP LENGTH belongs to the simulation (PhysicsWorld), which is why
		// AdvanceFixedStep takes it: this clock accumulates only what the
		// simulation actually ran.
		float GetFixedDeltaTime() const { return m_fFixedDeltaTime; }
		float GetFixedTime() const { return m_fFixedTime; }
		int64 GetFixedStepCount() const { return m_nFixedStepCount; }

		// Adds one fixed step of the given length to the fixed clock. A length the
		// clock cannot use (negative, NaN) adds nothing rather than moving the
		// simulation's clock backwards.
		void AdvanceFixedStep(float fFixedDeltaSeconds);

		// Smoothed frames per second, so a readout does not flicker.
		float GetFramesPerSecond() const { return m_fFramesPerSecond; }

		// -------- Time scale --------
		// 1 = real time, 0 = paused, 2 = twice as fast. A negative or unusable
		// value is clamped to 0: this clock never runs backwards.
		float GetTimeScale() const { return m_fTimeScale; }
		void SetTimeScale(float fTimeScale);

		// -------- Frame-step mode --------
		// True while every frame advances the clock by GetFixedDeltaSeconds
		// instead of by what the host measured.
		bool IsFixedTimeStep() const { return m_fFixedDeltaSeconds > 0.0f; }

		// The step a fixed-time run advances by, in seconds; 0 = wall clock.
		float GetFixedDeltaSeconds() const { return m_fFixedDeltaSeconds; }
		void SetFixedDeltaSeconds(float fFixedDeltaSeconds);

		// -------- Stall guard --------
		// Longest MEASURED frame the clock accepts, in seconds. A
		// configured fixed step is never clamped: it is a setting, not a
		// measurement.
		float GetMaximumDeltaSeconds() const { return m_fMaximumDeltaSeconds; }
		void SetMaximumDeltaSeconds(float fMaximumDeltaSeconds);

	private:
		// The registry in Core/EngineServices.h owns this service's storage and
		// lifetime, so it has to be able to construct it.
		friend class EngineServices;

		Time() = default;

		// How far one frame moves the smoothed frame rate towards the frame's
		// own value: a low weight keeps the readout steady, a high one follows
		// a hitch quickly.
		static constexpr float k_fFrameRateSmoothingWeight = 0.1f;

		// Folds one frame's duration into the smoothed frame rate.
		void UpdateFramesPerSecond(float fFrameSeconds);

		float m_fDeltaTime = 0.0f;
		float m_fUnscaledDeltaTime = 0.0f;
		float m_fElapsedTime = 0.0f;
		float m_fUnscaledElapsedTime = 0.0f;
		float m_fTimeScale = 1.0f;
		float m_fFixedDeltaSeconds = 0.0f;
		float m_fMaximumDeltaSeconds = k_fDefaultMaximumDeltaSeconds;
		float m_fFramesPerSecond = 0.0f;
		uint64 m_nFrameCount = 0;
		float m_fFixedDeltaTime = 0.0f;
		float m_fFixedTime = 0.0f;
		int64 m_nFixedStepCount = 0;
	};
}
