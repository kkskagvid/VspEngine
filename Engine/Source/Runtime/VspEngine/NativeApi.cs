using System;

namespace VspEngine
{
	/// <summary>
	/// Raw P/Invoke bindings against the native engine core (VspCore.dll). These
	/// functions form the C# -&gt; C++ direction of the interop bridge; the C++ host
	/// calls back into managed code through NativeBridge.
	///
	/// THE CLASS IS PARTIAL, and the declarations live under <c>Impl/</c>, one file
	/// per feature named <c>&lt;Feature&gt;Impl.cs</c> (InputImpl, SceneImpl,
	/// PhysicsImpl, ...). What stays HERE is the class's own contract: the library
	/// every declaration binds to, and the rule the files follow - one declaration
	/// per native export, the same name and the same argument order.
	///
	/// The graphics half of the interop (VspRhi_*) is not here: it lives beside the
	/// graphics API it belongs to, in Rendering/RhiApi.cs.
	/// </summary>
	internal static partial class NativeApi
	{
		private const string LibraryName = "VspCore";
	}
}
