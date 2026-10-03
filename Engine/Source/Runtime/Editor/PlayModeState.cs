namespace VspEditor
{
	/// <summary>
	/// WHAT A SIMULATION SESSION CAN BE DOING. The three states are the three things
	/// the clock can be asked for: run (Playing), hold (Paused) and be put back the
	/// way it was found (Stopped), which is why there is no fourth "stopping".
	/// </summary>
	public enum PlayModeState
	{
		/// <summary>No session: the clock is frozen and the game is not advancing.</summary>
		Stopped,

		/// <summary>A session is running and the clock advances the simulation.</summary>
		Playing,

		/// <summary>A session is open but frozen: the state is kept, time is not.</summary>
		Paused,
	}
}
