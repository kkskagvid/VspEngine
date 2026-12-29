using System;
using VspTests;
using VspEngine.UI.IMGUI;

int iFailures = 0;
Run("UAssets", UAssetsTests.Run);
Run("Workspace", EditorWorkspaceTests.Run);
Run("Immediate-mode controls", ImGuiUtilityTests.Run);
Run("Editor windows", EditorWindowSelfTest.Run);
return iFailures == 0 ? 0 : 1;

void Run(string sName, Suite fnRun)
{
	Console.WriteLine(sName);
	iFailures += fnRun(out string sReport);
	Console.WriteLine(sReport);
}

delegate int Suite(out string sReport);
