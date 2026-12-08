#include "Core/RuntimePCH.h"

#include "ScriptBackend/Cursor.h"
#include "Core/Input/InputManager.h"

namespace Vsp
{
	CursorMode Cursor::GetMode()
	{
		return InputManager::Get().GetCursorMode();
	}

	void Cursor::SetMode(CursorMode eMode)
	{
		InputManager::Get().SetCursorMode(eMode);
	}

	bool Cursor::IsPointerTaken()
	{
		return InputManager::Get().IsPointerTaken();
	}

	bool Cursor::IsPointerAllowed()
	{
		return InputManager::Get().IsCursorLockAllowed();
	}

	void Cursor::SetPointerAllowed(bool bIsAllowed)
	{
		InputManager::Get().SetCursorLockAllowed(bIsAllowed);
	}
}
