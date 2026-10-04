using System;
using System.Globalization;

using VspEngine;

namespace VspEditor
{
	/// <summary>
	/// THE EDITOR'S SIMULATION SWITCH: whether the game is being PLAYED, PAUSED or
	/// left alone.
	///
	/// WHAT PLAY MODE IS, HERE. There is no second world, no copy of the scene and
	/// no snapshot of the game objects - what a person plays is the SAME scene the
	/// editor is looking at, advanced by the engine's own clock. That is why this
	/// class is so small: playing is turning the clock on, pausing is turning it
	/// off, and stopping is putting the clock back the way it was found. The engine
	/// already has the whole simulation; all the editor has to own is WHEN it runs.
	///
	/// THE CLOCK IS <see cref="Time.TimeScale"/>, so that is what the three states
	/// write: Playing sets it to 1, Paused and Stopped set it to 0. THE VALUE FOUND
	/// ON THE WAY IN IS KEPT, down to the bit, and stopping puts it back - a game
	/// that launched with a time scale of one half, or of zero, gets its own value
	/// back rather than the editor's idea of a default. Overwriting a user's time
	/// scale with a literal 1.0 would be the editor quietly changing the game.
	///
	/// WHY DeltaTime CANNOT MEASURE A PLAY SESSION. DeltaTime is engine time, and
	/// engine time is exactly what is being switched off - it is 0 in EVERY paused
	/// frame - so the play clock here is accumulated from
	/// <see cref="Time.UnscaledDeltaTime"/>, which is how long the machine really
	/// took, and from <see cref="Time.FrameCount"/>, which the clock counts whether
	/// or not its step is zero. A paused session therefore still reports the time
	/// and the frames it has played, which is the whole point of reporting them.
	///
	/// NOTHING THROWS. An action that does not apply - Pause while stopped, Resume
	/// while stopped - LOGS the reason and changes nothing, because a button that
	/// was pressed a frame too late must not take the run down with it.
	/// </summary>
	public static class PlayMode
	{
		/// <summary>The time scale a running simulation runs at.</summary>
		internal const float PlayingTimeScale = 1.0f;

		/// <summary>The time scale a paused or stopped simulation runs at: frozen.</summary>
		internal const float FrozenTimeScale = 0.0f;

		/// <summary>
		/// The time scale that was in force when Play was entered, written back by
		/// Stop. It is remembered per play session, so stopping twice restores the
		/// user's value once and does not restore it twice.
		/// </summary>
		private static float timeScaleBeforePlay;

		/// <summary>
		/// True once <see cref="timeScaleBeforePlay"/> has been filled in by a
		/// Play. Stopping restores a snapshot only when there is one: a Stop out of
		/// STOPPED state must not write an unset (zero) value over the user's scale.
		/// </summary>
		private static bool hasTimeScaleSnapshot;

		private static PlayModeState state = PlayModeState.Stopped;
		private static long playFrameStart;
		private static bool hasPlayFrameStart;
		private static double playedSeconds;

		// The one-frame step: a paused session lets EXACTLY one frame through. The frame
		// the request was made in is remembered, so the call that refreezes the clock can
		// tell "the same frame" from "the frame the step ran in" - the play clock is
		// accumulated more than once per frame (the editor's own frame and the Game view's
		// draw), and a step that refroze on the second call would never run a frame.
		private static bool isStepPending;
		private static long stepFrameIndex;

		/// <summary>What the simulation is doing right now.</summary>
		public static PlayModeState State => state;

		/// <summary>True while the game is being played and the clock is running.</summary>
		public static bool IsPlaying => state == PlayModeState.Playing;

		/// <summary>True while a play session is paused and the clock is frozen.</summary>
		public static bool IsPaused => state == PlayModeState.Paused;

		/// <summary>True while there is no play session and the clock is frozen.</summary>
		public static bool IsStopped => state == PlayModeState.Stopped;

		/// <summary>True while a play session is open: playing or paused, not stopped.</summary>
		public static bool IsActive => state != PlayModeState.Stopped;

		/// <summary>Frames the engine advanced since Play, counted from the frame clock.</summary>
		public static long PlayedFrameCount { get; private set; }

		/// <summary>Seconds the current play session has run, measured unscaled.</summary>
		public static float PlayedSeconds => (float)playedSeconds;

		/// <summary>
		/// The time scale that will be put back by Stop, or the engine's current
		/// value when no play session has opened one yet.
		/// </summary>
		public static float SavedTimeScale => hasTimeScaleSnapshot ? timeScaleBeforePlay : Time.TimeScale;

		/// <summary>
		/// Starts or restarts the simulation: the previous time scale is kept, the
		/// play counters start from zero, and the clock is set to run. A Play while a
		/// session is open RESTARTS it rather than doing nothing, so the button always
		/// does what it says.
		/// </summary>
		public static void Play()
		{
			if (state == PlayModeState.Stopped)
			{
				// The snapshot is taken ONCE per session, on the way in. A Play that
				// restarts a paused or running session keeps the snapshot it already
				// has, because the user's setting has not changed under it.
				timeScaleBeforePlay = Time.TimeScale;
				hasTimeScaleSnapshot = true;
			}

			ResetPlayCounters();
			SetState(PlayModeState.Playing, "Play() was called");
			isStepPending = false;
			Time.TimeScale = PlayingTimeScale;
		}

		/// <summary>
		/// Freezes the simulation without losing the session: the clock stops, the
		/// play counters stay where they are. A Pause with nothing running is
		/// reported and ignored.
		/// </summary>
		public static void Pause()
		{
			if (state != PlayModeState.Playing)
			{
				Debug.LogError("PlayMode: Pause() was called while the simulation is " + DescribeState(state)
					+ "; only a playing simulation can be paused, so the state is unchanged.");
				return;
			}

			SetState(PlayModeState.Paused, "Pause() was called");
			Time.TimeScale = FrozenTimeScale;
		}

		/// <summary>
		/// Starts a paused session running again. A Resume that has nothing to resume
		/// is reported and ignored.
		/// </summary>
		public static void Resume()
		{
			if (state != PlayModeState.Paused)
			{
				Debug.LogError("PlayMode: Resume() was called while the simulation is " + DescribeState(state)
					+ "; only a paused simulation can be resumed, so the state is unchanged.");
				return;
			}

			SetState(PlayModeState.Playing, "Resume() was called");
			isStepPending = false;
			Time.TimeScale = PlayingTimeScale;
		}

		/// <summary>
		/// LETS EXACTLY ONE FRAME THROUGH a paused session: the clock is turned on for the
		/// frame the request was made in, and the next frame's own play-clock update turns
		/// it off again (<see cref="AccumulatePlayClock" />). The session stays PAUSED -
		/// stepping is a way to advance a held simulation, not a way to leave the hold -
		/// so the counters and the state are untouched.
		///
		/// A step with nothing paused is reported and ignored, for the same reason Pause
		/// with nothing playing is: a control pressed a frame too late must not take the
		/// run down with it, and it must not silently start a session either.
		/// </summary>
		public static void Step()
		{
			if (state != PlayModeState.Paused)
			{
				Debug.LogError("PlayMode: Step() was called while the simulation is " + DescribeState(state)
					+ "; only a paused simulation can be stepped one frame, so nothing was stepped.");
				return;
			}

			isStepPending = true;
			stepFrameIndex = Time.FrameCount;
			Time.TimeScale = PlayingTimeScale;
			Debug.Log("PlayMode: the paused simulation was stepped one frame; the clock runs for this frame and is held again.");
		}

		/// <summary>True while a one-frame step is waiting for its frame to run.</summary>
		public static bool IsStepPending => isStepPending;

		/// <summary>
		/// Ends the play session and puts the time scale found on the way in back,
		/// change for change. A Stop that has nothing to stop is reported and ignored;
		/// it does not run a second restoration over the user's value.
		/// </summary>
		public static void Stop()
		{
			if (state == PlayModeState.Stopped)
			{
				Debug.LogError("PlayMode: Stop() was called while the simulation is already stopped; "
					+ "nothing was stopped and the time scale is unchanged.");
				return;
			}

			// WHAT THE SESSION DID IS READ BEFORE THE COUNTERS GO: a stop that
			// reported zeros would be a stop that forgot the whole session.
			long sessionFrameCount = PlayedFrameCount;
			float sessionSeconds = PlayedSeconds;
			string previousDescription = DescribeState(state);
			bool wasRunning = state == PlayModeState.Playing;

			state = PlayModeState.Stopped;
			isStepPending = false;
			Time.TimeScale = hasTimeScaleSnapshot ? timeScaleBeforePlay : FrozenTimeScale;
			hasTimeScaleSnapshot = false;
			ResetPlayCounters();

			Debug.Log("PlayMode: stopped from " + previousDescription + "; the engine time scale is back to "
				+ FormatTimeScale(Time.TimeScale) + ". The session ran " + sessionFrameCount + " frame(s) in "
				+ FormatSeconds(sessionSeconds) + " second(s)."
				+ (wasRunning ? "" : " It was paused, so the frames it did play are the frames before the pause."));
		}

		/// <summary>
		/// The one action a Play/Pause toggle key needs: Stopped starts a session,
		/// Playing freezes it, Paused lets it run again. Every state has exactly one
		/// next state, so a held key cannot leave the simulation in a state no button
		/// could have reached.
		/// </summary>
		public static void Toggle()
		{
			switch (state)
			{
				case PlayModeState.Stopped:
					Play();
					return;
				case PlayModeState.Playing:
					Pause();
					return;
				default:
					Resume();
					return;
			}
		}

		/// <summary>
		/// Forgets the session WITHOUT touching the clock: the state is returned to
		/// Stopped and the counters to zero, and the time scale is left exactly as it
		/// is. It is what a host calls on shutdown, where there is no user setting
		/// left to protect and writing one more value would be pointless.
		/// </summary>
		public static void Reset()
		{
			state = PlayModeState.Stopped;
			isStepPending = false;
			hasTimeScaleSnapshot = false;
			timeScaleBeforePlay = FrozenTimeScale;
			ResetPlayCounters();
		}

		/// <summary>
		/// Adds one frame to the play clock. A host that runs its own fixed-step
		/// frame loop calls this once per simulated frame; the editor's Game view
		/// calls it from the draw of every frame, which is the frame the engine just
		/// advanced. Nothing is added while the session is stopped or paused, because
		/// a paused session is not playing.
		/// </summary>
		public static void AccumulatePlayClock()
		{
			// THE STEP IS ENDED HERE, and by the ENGINE's frame number rather than by the
			// number of times this is called: the frame the step was asked for must run,
			// and the frame after it is the one that holds the clock again.
			if (isStepPending && Time.FrameCount > stepFrameIndex)
			{
				isStepPending = false;
				Time.TimeScale = FrozenTimeScale;
			}

			if (state == PlayModeState.Stopped)
			{
				return;
			}

			// The frame count comes from the ENGINE's clock, so the two numbers
			// reported - seconds and frames - are measured against the same frames the
			// simulation ran, not against how often a view happened to draw. The
			// starting frame is remembered with its OWN flag: frame 0 is a legitimate
			// reading, and a zero used as a sentinel would restart the count on every
			// frame of a session that began at frame 0.
			if (!hasPlayFrameStart)
			{
				hasPlayFrameStart = true;
				playFrameStart = Time.FrameCount;
			}

			PlayedFrameCount = Time.FrameCount - playFrameStart;
			if (state == PlayModeState.Playing)
			{
				playedSeconds += Time.UnscaledDeltaTime;
			}
		}

		/// <summary>One line describing the simulation, for a view's own report.</summary>
		public static string Describe()
		{
			return DescribeState(state) + ", " + PlayedFrameCount + " frame(s) played in "
				+ FormatSeconds(PlayedSeconds) + " second(s)";
		}

		/// <summary>The state's name as a one-word word a person reads, not a symbol.</summary>
		internal static string DescribeState(PlayModeState modeState)
		{
			switch (modeState)
			{
				case PlayModeState.Playing:
					return "playing";
				case PlayModeState.Paused:
					return "paused";
				default:
					return "stopped";
			}
		}

		private static void SetState(PlayModeState nextState, string reason)
		{
			if (state == nextState)
			{
				return;
			}

			PlayModeState previousState = state;
			state = nextState;
			Debug.Log("PlayMode: " + DescribeState(previousState) + " -> " + DescribeState(nextState)
				+ " (" + reason + "); the engine time scale is " + FormatTimeScale(Time.TimeScale) + ".");
		}

		private static void ResetPlayCounters()
		{
			playFrameStart = 0;
			hasPlayFrameStart = false;
			PlayedFrameCount = 0;
			playedSeconds = 0.0;
		}

		/// <summary>
		/// A time scale as one line, INVARIANT: a value an automated run reads out of
		/// a log must not change with the machine's decimal separator.
		/// </summary>
		internal static string FormatTimeScale(float timeScale) =>
			timeScale.ToString("0.###", CultureInfo.InvariantCulture);

		internal static string FormatSeconds(float seconds) =>
			seconds.ToString("0.0", CultureInfo.InvariantCulture);
	}
}
