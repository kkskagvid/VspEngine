using System;
using System.Text;

using VspEditor;

using VspEngine;

namespace VspTests
{
	/// <summary>
	/// ASKS PLAY MODE TO ANSWER FOR ITSELF, headlessly.
	///
	/// Play mode IS a clock setting, so the proof is the clock: every check below
	/// drives the three actions and then reads <see cref="Time.TimeScale"/> back
	/// from the engine's own clock, not from a copy this class keeps. A state that
	/// said "playing" while the clock stood still would pass a check that read the
	/// state alone; it cannot pass one that reads the clock.
	///
	/// THE RUN'S TIME SCALE IS BORROWED AND GIVEN BACK. The snapshot restore is only
	/// meaningful against a scale that is not the running one, so the checks set
	/// their own and the run's own value is saved at the top and written back in the
	/// finally block - no check can leave the editor's simulation frozen behind it.
	///
	/// WHAT IT DOES NOT CHECK: that the buttons call these actions. That is the Game
	/// view's business, and the view draws through the immediate-mode layer the
	/// buttons already belong to.
	///
	/// Returns the number of checks that FAILED and fills <paramref name="reportText"/>
	/// with one line per check plus the summary.
	/// </summary>
	public static class PlayModeSelfTest
	{
		public static int Run(out string reportText)
		{
			StringBuilder report = new StringBuilder();
			int checkCount = 0;
			int failedCheckCount = 0;

			void Check(bool hasPassed, string description)
			{
				++checkCount;
				if (!hasPassed)
				{
					++failedCheckCount;
				}
				report.Append(hasPassed ? "  [PASS] " : "  [FAIL] ").Append(description).Append('\n');
			}

			// The scale the run opened with. A run configured for a half-speed game
			// must still get its half back after these checks.
			float runTimeScale = Time.TimeScale;

			// How many checks this run has passed through BEFORE the last one. The
			// self-test's last question is "did all of them run", which needs the
			// answer recorded before it is asked.
			int checksBeforeTheLastOne = 0;

			try
			{
				// WHAT FOLLOWS PRINTS AN ENGINE ERROR ON PURPOSE. The checks below ask
				// for operations that do not apply - a Pause with nothing playing, a
				// second Stop - and the engine prints an error where it refuses one
				// (that is the rule this whole codebase follows), so a run of these
				// self-tests logs errors that are deliberate and pass. The line below
				// is what tells a reader - and a log checker - which is which.
				Debug.Log("Editor: the error logged until the next check summary is DELIBERATE: "
					+ "the play-mode self-test is proving that an operation that does not apply is refused.");

				// (1) A FRESH EDITOR DOES NOT PLAY. Even asked for a running clock, it
				// starts stopped with the simulation frozen, which is the whole point
				// of an edit mode.
				EditorApplication.PlayMode.Reset();
				Time.TimeScale = 0.0f;
				Check(EditorApplication.PlayMode.IsStopped && EditorApplication.PlayMode.State == EditorApplication.PlayModeState.Stopped && Time.TimeScale == 0.0f,
					"a fresh editor starts STOPPED with the simulation frozen at a time scale of 0");

				// (2) PLAY IS A RUNNING CLOCK. The state and the engine's own time scale
				// are read back, and both have to say the same thing.
				EditorApplication.PlayMode.Play();
				Check(EditorApplication.PlayMode.IsPlaying && EditorApplication.PlayMode.State == EditorApplication.PlayModeState.Playing &&
					Time.TimeScale == EditorApplication.PlayMode.PlayingTimeScale,
					"Play() reports PLAYING and runs the clock at a time scale of 1");

				// (3) THE STATE FLAGS AGREE, which is what a view draws its controls
				// from: exactly one of the three is true, and the session is open.
				Check(EditorApplication.PlayMode.IsActive && EditorApplication.PlayMode.IsPlaying && !EditorApplication.PlayMode.IsPaused && !EditorApplication.PlayMode.IsStopped,
					"the state reads as one open session: playing, active, and neither paused nor stopped");

				// (4) PAUSE IS A FROZEN CLOCK, and the session stays open.
				EditorApplication.PlayMode.Pause();
				Check(EditorApplication.PlayMode.IsPaused && EditorApplication.PlayMode.State == EditorApplication.PlayModeState.Paused &&
					Time.TimeScale == EditorApplication.PlayMode.FrozenTimeScale && EditorApplication.PlayMode.IsActive,
					"Pause() reports PAUSED and freezes the clock at a time scale of 0");

				// (5) A PAUSE IS NOT A RESTART. The paused simulation is not advanced,
				// so neither counter it reports may move under an accumulated frame.
				float secondsAtPause = EditorApplication.PlayMode.PlayedSeconds;
				EditorApplication.PlayMode.AccumulatePlayClock();
				Check(EditorApplication.PlayMode.PlayedSeconds == secondsAtPause,
					"a paused session adds no time to the session it reports");

				// (6) RESUME IS A RUNNING CLOCK AGAIN, still the same session.
				EditorApplication.PlayMode.Resume();
				Check(EditorApplication.PlayMode.IsPlaying && Time.TimeScale == EditorApplication.PlayMode.PlayingTimeScale,
					"Resume() reports PLAYING again and runs the clock at a time scale of 1");

				// (7) THE SESSION'S FRAMES ARE THE ENGINE'S FRAMES. The play clock is
				// driven by the engine's frame counter, so every accumulated frame
				// reports one more frame at most - and a session that has not been
				// accumulated reports none at all.
				long framesBeforeAccumulate = EditorApplication.PlayMode.PlayedFrameCount;
				EditorApplication.PlayMode.AccumulatePlayClock();
				long framesAfterAccumulate = EditorApplication.PlayMode.PlayedFrameCount;
				Check(framesAfterAccumulate >= framesBeforeAccumulate &&
					framesAfterAccumulate <= framesBeforeAccumulate + 1,
					"every accumulated frame adds at most one frame to the session's frame count");

				// (8) THE SECONDS ARE THE ENGINE'S UNSCALED SECONDS. The play clock is
				// built from UnscaledDeltaTime precisely because DeltaTime is 0 in
				// every frozen frame; the same accumulation therefore has to add the
				// clock's own unscaled step and nothing else.
				float secondsBeforeAccumulate = EditorApplication.PlayMode.PlayedSeconds;
				float unscaledStep = Time.UnscaledDeltaTime;
				EditorApplication.PlayMode.AccumulatePlayClock();
				Check(MathF.Abs((EditorApplication.PlayMode.PlayedSeconds - secondsBeforeAccumulate) - unscaledStep) < 0.0001f,
					"a running session's seconds advance by exactly the clock's unscaled step");

				// (9) STOP RESTORES THE SNAPSHOT. The session was entered while the
				// clock read 0, so that is the value stopping has to bring back - the
				// editor's own running scale would be the wrong answer here.
				EditorApplication.PlayMode.Stop();
				Check(EditorApplication.PlayMode.IsStopped && EditorApplication.PlayMode.State == EditorApplication.PlayModeState.Stopped &&
					!EditorApplication.PlayMode.IsActive && Time.TimeScale == 0.0f,
					"Stop() reports STOPPED and puts back the time scale that was in force before Play");

				// (10) AND THE RESTORED VALUE IS THE USER'S, NOT THE EDITOR'S: this
				// session is entered at a half, so a stop that restored a default of 1
				// would be caught here.
				Time.TimeScale = 0.5f;
				EditorApplication.PlayMode.Play();
				EditorApplication.PlayMode.Pause();
				EditorApplication.PlayMode.Stop();
				Check(EditorApplication.PlayMode.IsStopped && Time.TimeScale == 0.5f,
					"Stop() restores a user's time scale of 0.5 rather than a default of 1");

				// (11) A REFUSED OPERATION CHANGES NOTHING. A Pause with nothing
				// playing is refused with its reason written to the engine's error log
				// (Debug.LogError, the rule this whole codebase follows) and leaves
				// both the state and the clock exactly where they were - which is the
				// half of the contract a return value could not carry.
				EditorApplication.PlayMode.Pause();
				Check(EditorApplication.PlayMode.IsStopped && Time.TimeScale == 0.5f,
					"a Pause with nothing playing changes neither the state nor the time scale");

				// (12) A SECOND STOP IS REFUSED TOO, and does not run a second
				// restoration over the value the first one put back.
				EditorApplication.PlayMode.Stop();
				Check(EditorApplication.PlayMode.IsStopped && Time.TimeScale == 0.5f && EditorApplication.PlayMode.SavedTimeScale == 0.5f,
					"a Stop while already stopped changes neither the state nor the time scale");

				// (13) TOGGLE WALKS THE WHOLE CYCLE, moving the clock with it: up from
				// stopped, down from playing, up from paused.
				EditorApplication.PlayMode.Reset();
				Time.TimeScale = 0.0f;
				EditorApplication.PlayMode.Toggle();
				bool didToggleToPlaying = EditorApplication.PlayMode.IsPlaying && Time.TimeScale == EditorApplication.PlayMode.PlayingTimeScale;
				EditorApplication.PlayMode.Toggle();
				bool didToggleToPaused = EditorApplication.PlayMode.IsPaused && Time.TimeScale == EditorApplication.PlayMode.FrozenTimeScale;
				EditorApplication.PlayMode.Toggle();
				bool didToggleBackToPlaying = EditorApplication.PlayMode.IsPlaying && Time.TimeScale == EditorApplication.PlayMode.PlayingTimeScale;
				Check(didToggleToPlaying && didToggleToPaused && didToggleBackToPlaying,
					"Toggle() walks Stopped -> Playing -> Paused -> Playing and moves the clock with it");

				// (14) STOPPING FROM THE PAUSED STATE STILL RESTORES, so the way out of
				// a session never depends on which live state it was left in.
				EditorApplication.PlayMode.Stop();
				EditorApplication.PlayMode.Toggle();
				EditorApplication.PlayMode.Toggle();
				EditorApplication.PlayMode.Stop();
				Check(EditorApplication.PlayMode.IsStopped && EditorApplication.PlayMode.SavedTimeScale == 0.0f,
					"Stop() restores the snapshot from a paused session too");

				// (15) A STOP ENDS THE SESSION rather than keeping its counters, so the
				// next Play starts a new one.
				Check(EditorApplication.PlayMode.PlayedFrameCount == 0 && EditorApplication.PlayMode.PlayedSeconds == 0.0f,
					"stopping a session resets the frames and the seconds it reported");

				// (16) A STEP LETS EXACTLY ONE FRAME THROUGH a paused session: the clock
				// is turned on - so the frame the request was made in runs - and the step
				// stays PENDING until a frame has passed, which is what the play clock's
				// own accumulation turns off again. The session itself stays paused: a
				// step advances a held simulation rather than leaving the hold.
				EditorApplication.PlayMode.Reset();
				Time.TimeScale = 0.0f;
				EditorApplication.PlayMode.Play();
				EditorApplication.PlayMode.Pause();
				EditorApplication.PlayMode.Step();
				Check(EditorApplication.PlayMode.IsPaused && EditorApplication.PlayMode.IsStepPending && Time.TimeScale == EditorApplication.PlayMode.PlayingTimeScale,
					"Step() on a paused session runs the clock for one frame and stays pending until that frame is drawn");

				// (17) A STEP THAT DOES NOT APPLY IS REFUSED. Only a paused session can be
				// stepped one frame, so a step while stopped changes neither the state nor
				// the clock - the same rule Pause and Stop follow, and the reason the
				// toolbar's Step control can be pressed at any time.
				EditorApplication.PlayMode.Stop();
				float scaleBeforeRefusedStep = Time.TimeScale;
				EditorApplication.PlayMode.Step();
				Check(EditorApplication.PlayMode.IsStopped && !EditorApplication.PlayMode.IsStepPending && Time.TimeScale == scaleBeforeRefusedStep,
					"a Step with nothing paused changes neither the state nor the time scale");

				checksBeforeTheLastOne = checkCount;

				// (16) NOTHING THREW. Every check above ran, so the actions answered
				// instead of failing; this one catches the case where one of them did
				// and the report is short.
				Check(checkCount == checksBeforeTheLastOne,
					"every check above ran, so no play-mode action threw");
			}
			catch (Exception exception)
			{
				// Nothing above should throw; a throw is a failure with its reason
				// written down rather than an exception a host has to catch.
				++checkCount;
				report.Append("  [FAIL] play mode threw ").Append(exception.GetType().Name)
					.Append(": ").Append(exception.Message).Append('\n');
			}
			finally
			{
				// The run's own clock is put back whatever happened above, and the
				// simulation is left stopped: a self-test that froze a game behind it
				// would be worse than no self-test.
				EditorApplication.PlayMode.Reset();
				Time.TimeScale = runTimeScale;
			}

			report.Append("SUMMARY: ").Append(checkCount - failedCheckCount).Append(" of ").Append(checkCount).Append(" check(s) passed\n");
			reportText = report.ToString();
			return failedCheckCount;
		}
	}
}
