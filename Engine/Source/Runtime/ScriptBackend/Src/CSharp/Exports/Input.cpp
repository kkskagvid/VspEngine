#include "Core/RuntimePCH.h"

#include "ScriptBackend/Input.h"
#include "Core/Input/InputManager.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Keyboard
	// -------------------------------------------------------------------------

	bool Input::IsKeyDown(KeyCode eKey)
	{
		return InputManager::Get().IsKeyDown(eKey);
	}

	bool Input::WasKeyPressed(KeyCode eKey)
	{
		return InputManager::Get().WasKeyPressed(eKey);
	}

	bool Input::WasKeyReleased(KeyCode eKey)
	{
		return InputManager::Get().WasKeyReleased(eKey);
	}

	// -------------------------------------------------------------------------
	// Modifier keys
	// -------------------------------------------------------------------------

	bool Input::IsModifierDown(InputModifier eModifier)
	{
		return InputManager::Get().IsModifierDown(eModifier);
	}

	bool Input::WasModifierPressed(InputModifier eModifier)
	{
		return InputManager::Get().WasModifierPressed(eModifier);
	}

	bool Input::WasModifierReleased(InputModifier eModifier)
	{
		return InputManager::Get().WasModifierReleased(eModifier);
	}

	bool Input::IsAnyModifierDown()
	{
		return InputManager::Get().IsAnyModifierDown();
	}

	// -------------------------------------------------------------------------
	// Mouse
	// -------------------------------------------------------------------------

	bool Input::IsMouseButtonDown(int32 nButton)
	{
		return InputManager::Get().IsMouseButtonDown(nButton);
	}

	bool Input::WasMouseButtonPressed(int32 nButton)
	{
		return InputManager::Get().WasMouseButtonPressed(nButton);
	}

	bool Input::WasMouseButtonReleased(int32 nButton)
	{
		return InputManager::Get().WasMouseButtonReleased(nButton);
	}

	float Input::GetMousePositionX()
	{
		return InputManager::Get().GetMousePositionX();
	}

	float Input::GetMousePositionY()
	{
		return InputManager::Get().GetMousePositionY();
	}

	float Input::GetMouseDeltaX()
	{
		return InputManager::Get().GetMouseDeltaX();
	}

	float Input::GetMouseDeltaY()
	{
		return InputManager::Get().GetMouseDeltaY();
	}

	// -------------------------------------------------------------------------
	// Raw input
	// -------------------------------------------------------------------------

	bool Input::IsRawInputAvailable()
	{
		return InputManager::Get().IsRawInputAvailable();
	}

	bool Input::IsRawInputEnabled()
	{
		return InputManager::Get().IsRawInputEnabled();
	}

	bool Input::SetRawInputEnabled(bool bIsEnabled)
	{
		return InputManager::Get().SetRawInputEnabled(bIsEnabled);
	}

	float Input::GetRawMouseDeltaX()
	{
		return InputManager::Get().GetRawMouseDeltaX();
	}

	float Input::GetRawMouseDeltaY()
	{
		return InputManager::Get().GetRawMouseDeltaY();
	}

	// -------------------------------------------------------------------------
	// Wheel / typed text
	// -------------------------------------------------------------------------

	float Input::GetScrollX()
	{
		return InputManager::Get().GetScrollX();
	}

	float Input::GetScrollY()
	{
		return InputManager::Get().GetScrollY();
	}

	bool Input::PopTypedCharacter(uint32& outCodePoint)
	{
		return InputManager::Get().PopTypedCharacter(outCodePoint);
	}
}
