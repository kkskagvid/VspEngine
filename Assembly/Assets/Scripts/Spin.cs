using VspEngine;

namespace Assembly.Assets
{
	/// <summary>
	/// A SCRIPT THE PROJECT SHIPS AS AN ASSET, not as part of the game assembly: the
	/// project's asset folder is what the editor's Project panel browses, and a script
	/// asset is one of the kinds it has to be able to show. The assembly's own code
	/// lives at the project root (Assembly/*.cs); this file is excluded from it in
	/// Assembly.csproj, which is what keeps a resource from becoming part of the build.
	/// </summary>
	public sealed class Spin : ScriptBehaviour
	{
		/// <summary>Turns the object a quarter turn every second.</summary>
		public override void OnUpdate(float deltaTime)
		{
			Transform.LocalEulerAngles += new System.Numerics.Vector3(0.0f, 90.0f * deltaTime, 0.0f);
		}
	}
}
