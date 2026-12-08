#include "Core/RuntimePCH.h"

#include "Core/PlatformMisc.h"
#include "Core/EngineServices.h"
#include "Core/Events/InputEvents.h"
#include "Core/Input/InputManager.h"
#include "Core/Logging/Log.h"

namespace Vsp
{
    static constexpr const char* kLogTag = "Input";

    InputManager& InputManager::Get()
    {
        // The registry owns this service: it is created here on first use,
        // reports a lookup from any thread but the one that created it, and is
        // destroyed explicitly by EngineServices::ShutdownAll().
        return EngineServices::GetService<InputManager>("InputManager");
    }

    // -------------------------------------------------------------------------
    // Input accumulation window (opened and closed by GameEngine)
    // -------------------------------------------------------------------------

    void InputManager::BeginInputFrame()
    {
        // The window opens: the events of this frame accumulate from here on.
        // Nothing has to be reset - the frame that just ended cleared its own
        // edges, and the state a game polls across frames (is the key held?)
        // is deliberately kept.
    }

    void InputManager::EndInputFrame()
    {
        // Clear per-frame edge state so the next frame starts fresh.
        for (int32 nKeyIndex = 0; nKeyIndex < k_nKeyStateCount; ++nKeyIndex)
        {
            m_bKeyPressedEdges[nKeyIndex] = false;
            m_bKeyReleasedEdges[nKeyIndex] = false;
        }

        for (int32 nButtonIndex = 0; nButtonIndex < k_nMouseButtonCount; ++nButtonIndex)
        {
            m_bMouseButtonPressedEdges[nButtonIndex] = false;
            m_bMouseButtonReleasedEdges[nButtonIndex] = false;
        }

        m_fMouseDeltaX = 0.0f;
        m_fMouseDeltaY = 0.0f;
        m_fRawMouseDeltaX = 0.0f;
        m_fRawMouseDeltaY = 0.0f;
        m_fScrollX = 0.0f;
        m_fScrollY = 0.0f;

        // Drop any unread typed characters.
        m_nTypedCharacterCount = 0;
        m_nTypedCharacterReadIndex = 0;

        // The pointer of a locked cursor goes back to the middle of the window
        // once the frame has read the movement it produced. Doing it HERE -
        // after the scripts have run and after the frame has been recorded - is
        // what keeps a frame's movement whole: the delta a script read came
        // from the player's hand, and the jump back to the middle happens after
        // nobody is looking.
        ApplyCursorMode();

        // ApplyCursorMode() has just decided whether the pointer may actually be
        // taken - the game ASKING for a locked cursor is not the same thing as
        // the run allowing it. Centring the pointer for a request that was
        // refused would move the user's cursor to a window they are not working
        // in, and every recentre is also a mouse message the next frame would
        // read as movement.
        if (m_bIsCursorLocked)
        {
            int32 nCentreX = 0;
            int32 nCentreY = 0;
            if (PlatformMisc::CentreCursorInWindow(m_pCursorWindowHandle, nCentreX, nCentreY))
            {
                m_fCursorCentreX = static_cast<float>(nCentreX);
                m_fCursorCentreY = static_cast<float>(nCentreY);
                m_bHasCursorCentre = true;

                m_fMousePositionX = static_cast<float>(nCentreX);
                m_fMousePositionY = static_cast<float>(nCentreY);
                m_bHasMousePosition = true;
            }
        }
    }

    // =========================================================================
    // Cursor
    // =========================================================================

    void InputManager::SetCursorWindowHandle(void* pWindowHandle)
    {
        if (m_bIsRawInputEnabled)
        {
            // The devices were registered for the window that is going away, so they
            // are unregistered before the handle they name stops existing.
            SetRawInputEnabled(false);
        }

        m_pCursorWindowHandle = pWindowHandle;

        // A capability question needs a window to ask about: without one there is
        // nothing that could report the device's own movement.
        m_bIsRawInputAvailable = (pWindowHandle != nullptr) && PlatformMisc::IsRawInputAvailable();
    }

    void InputManager::SetCursorMode(CursorMode eCursorMode)
    {
        if (m_eCursorMode == eCursorMode)
        {
            return;
        }

        m_eCursorMode = eCursorMode;
        m_bHasCursorCentre = false;
        ApplyCursorMode();
    }

    void InputManager::SetCursorLockAllowed(bool bIsCursorLockAllowed)
    {
        if (m_bIsCursorLockAllowed == bIsCursorLockAllowed)
        {
            return;
        }

        m_bIsCursorLockAllowed = bIsCursorLockAllowed;
        ApplyCursorMode();
    }

    void InputManager::ApplyCursorMode()
    {
        // Three things have to hold before the pointer may be taken: the game asked
        // for it, the run allows it, and the window is the one the player's input
        // goes to. A window in the background does not own the pointer, so
        // alt-tabbing away gives it back and returning takes it again - which the
        // per-frame call below does by itself.
        const bool bOwnsPointer = PlatformMisc::IsWindowFocused(m_pCursorWindowHandle);
        const bool bIsLocked = bOwnsPointer && m_bIsCursorLockAllowed && (m_eCursorMode == CursorMode::Locked);

        // A game that asked for the pointer and did not get it is told why once,
        // rather than being left to wonder why its cursor never went away.
        if (!m_bIsCursorLockAllowed && m_eCursorMode == CursorMode::Locked && !m_bHasReportedLockRefusal)
        {
            m_bHasReportedLockRefusal = true;
            LOG_INFO(kLogTag, "The game asked for a locked cursor, but this run leaves the pointer to the user (--no-cursor-lock).");
        }

        // A locked cursor is a hidden one: the pointer still moves and still
        // reports where it is, it is simply not drawn over the game.
        PlatformMisc::SetCursorVisible(!bIsLocked);

        // Confinement is part of TAKING the pointer, so it follows the same
        // decision as hiding and centring it: a request the run refused must not
        // trap the user's pointer inside a window they are not working in - and
        // a ClipCursor that the user's own pointer is outside of makes Windows
        // warp it back in, which arrives as a mouse movement the game never
        // asked for.
        if (!bIsLocked)
        {
            PlatformMisc::ReleaseCursorConfinement();
        }
        else
        {
            PlatformMisc::ConfineCursorToWindow(m_pCursorWindowHandle);
        }

        // This runs every frame, so only the transitions are worth a line - and
        // they are exactly what a run of the demo is checked against.
        if (bIsLocked != m_bIsCursorLocked)
        {
            m_bIsCursorLocked = bIsLocked;
            if (bIsLocked)
            {
                LOG_INFO(kLogTag, "Cursor locked: the pointer is hidden and held at the centre of the window.");
            }
            else
            {
                LOG_INFO(kLogTag, "Cursor released: the pointer is the user's again.");
            }
        }
    }

    void InputManager::OnEvent(Event& eEvent)
    {
        switch (eEvent.GetEventType())
        {
        case EventType::KeyPressed:
        {
            KeyPressedEvent& eKeyEvent = static_cast<KeyPressedEvent&>(eEvent);
            HandleKeyPressed(eKeyEvent.KeyCode, eKeyEvent.RepeatCount);
            break;
        }

        case EventType::KeyReleased:
        {
            KeyReleasedEvent& eKeyEvent = static_cast<KeyReleasedEvent&>(eEvent);
            HandleKeyReleased(eKeyEvent.KeyCode);
            break;
        }

        case EventType::KeyTyped:
        {
            KeyTypedEvent& eKeyEvent = static_cast<KeyTypedEvent&>(eEvent);
            HandleCharacterTyped(eKeyEvent.Codepoint);
            break;
        }

        case EventType::MouseMoved:
        {
            MouseMovedEvent& eMouseEvent = static_cast<MouseMovedEvent&>(eEvent);
            HandleMouseMoved(eMouseEvent.X, eMouseEvent.Y);
            break;
        }

        case EventType::MouseButtonPressed:
        {
            MouseButtonPressedEvent& eMouseEvent = static_cast<MouseButtonPressedEvent&>(eEvent);
            HandleMouseButtonPressed(eMouseEvent.Button);
            break;
        }

        case EventType::MouseButtonReleased:
        {
            MouseButtonReleasedEvent& eMouseEvent = static_cast<MouseButtonReleasedEvent&>(eEvent);
            HandleMouseButtonReleased(eMouseEvent.Button);
            break;
        }

        case EventType::MouseScrolled:
        {
            MouseScrolledEvent& eMouseEvent = static_cast<MouseScrolledEvent&>(eEvent);
            HandleMouseScrolled(eMouseEvent.XOffset, eMouseEvent.YOffset);
            break;
        }

        case EventType::RawMouseMoved:
        {
            RawMouseMovedEvent& eMouseEvent = static_cast<RawMouseMovedEvent&>(eEvent);
            HandleRawMouseMoved(eMouseEvent.DeltaX, eMouseEvent.DeltaY);
            break;
        }

        default:
            break;
        }
    }

    // =========================================================================
    // Keyboard
    // =========================================================================

    bool InputManager::IsKeyDown(KeyCode eKey) const
    {
        const int32 nKeyCode = static_cast<int32>(eKey);
        return IsValidKeyIndex(nKeyCode) && m_bKeyDownStates[nKeyCode];
    }

    bool InputManager::WasKeyPressed(KeyCode eKey) const
    {
        const int32 nKeyCode = static_cast<int32>(eKey);
        return IsValidKeyIndex(nKeyCode) && m_bKeyPressedEdges[nKeyCode];
    }

    bool InputManager::WasKeyReleased(KeyCode eKey) const
    {
        const int32 nKeyCode = static_cast<int32>(eKey);
        return IsValidKeyIndex(nKeyCode) && m_bKeyReleasedEdges[nKeyCode];
    }

    void InputManager::HandleKeyPressed(int32 nKeyCode, int32 nRepeatCount)
    {
        if (!IsValidKeyIndex(nKeyCode))
        {
            return;
        }

        // Repeat messages only refresh the edge when the key was not held before.
        if (!m_bKeyDownStates[nKeyCode])
        {
            m_bKeyDownStates[nKeyCode] = true;
            m_bKeyPressedEdges[nKeyCode] = true;
        }
    }

    void InputManager::HandleKeyReleased(int32 nKeyCode)
    {
        if (!IsValidKeyIndex(nKeyCode))
        {
            return;
        }

        if (m_bKeyDownStates[nKeyCode])
        {
            m_bKeyDownStates[nKeyCode] = false;
            m_bKeyReleasedEdges[nKeyCode] = true;
        }
    }

    // =========================================================================
    // Modifier keys
    // =========================================================================

    bool InputManager::IsModifierDown(InputModifier eModifier) const
    {
        // A generic modifier is down while EITHER of its sides is: a keyboard that
        // reports only the specific keys and a platform that reports only the generic
        // one therefore answer the same question the same way.
        switch (eModifier)
        {
        case InputModifier::Shift:
            return IsKeyDown(KeyCode::Shift) || IsKeyDown(KeyCode::LeftShift) || IsKeyDown(KeyCode::RightShift);
        case InputModifier::Control:
            return IsKeyDown(KeyCode::Control) || IsKeyDown(KeyCode::LeftControl) || IsKeyDown(KeyCode::RightControl);
        case InputModifier::Alt:
            return IsKeyDown(KeyCode::Alt) || IsKeyDown(KeyCode::LeftAlt) || IsKeyDown(KeyCode::RightAlt);
        case InputModifier::Super:
            return IsKeyDown(KeyCode::LeftWindows) || IsKeyDown(KeyCode::RightWindows);
        case InputModifier::LeftShift:
            return IsKeyDown(KeyCode::LeftShift);
        case InputModifier::RightShift:
            return IsKeyDown(KeyCode::RightShift);
        case InputModifier::LeftControl:
            return IsKeyDown(KeyCode::LeftControl);
        case InputModifier::RightControl:
            return IsKeyDown(KeyCode::RightControl);
        case InputModifier::LeftAlt:
            return IsKeyDown(KeyCode::LeftAlt);
        case InputModifier::RightAlt:
            return IsKeyDown(KeyCode::RightAlt);
        case InputModifier::LeftSuper:
            return IsKeyDown(KeyCode::LeftWindows);
        case InputModifier::RightSuper:
            return IsKeyDown(KeyCode::RightWindows);
        default:
            return false;
        }
    }

    bool InputManager::WasModifierPressed(InputModifier eModifier) const
    {
        switch (eModifier)
        {
        case InputModifier::Shift:
            return WasKeyPressed(KeyCode::Shift) || WasKeyPressed(KeyCode::LeftShift) || WasKeyPressed(KeyCode::RightShift);
        case InputModifier::Control:
            return WasKeyPressed(KeyCode::Control) || WasKeyPressed(KeyCode::LeftControl) || WasKeyPressed(KeyCode::RightControl);
        case InputModifier::Alt:
            return WasKeyPressed(KeyCode::Alt) || WasKeyPressed(KeyCode::LeftAlt) || WasKeyPressed(KeyCode::RightAlt);
        case InputModifier::Super:
            return WasKeyPressed(KeyCode::LeftWindows) || WasKeyPressed(KeyCode::RightWindows);
        case InputModifier::LeftShift:
            return WasKeyPressed(KeyCode::LeftShift);
        case InputModifier::RightShift:
            return WasKeyPressed(KeyCode::RightShift);
        case InputModifier::LeftControl:
            return WasKeyPressed(KeyCode::LeftControl);
        case InputModifier::RightControl:
            return WasKeyPressed(KeyCode::RightControl);
        case InputModifier::LeftAlt:
            return WasKeyPressed(KeyCode::LeftAlt);
        case InputModifier::RightAlt:
            return WasKeyPressed(KeyCode::RightAlt);
        case InputModifier::LeftSuper:
            return WasKeyPressed(KeyCode::LeftWindows);
        case InputModifier::RightSuper:
            return WasKeyPressed(KeyCode::RightWindows);
        default:
            return false;
        }
    }

    bool InputManager::WasModifierReleased(InputModifier eModifier) const
    {
        switch (eModifier)
        {
        case InputModifier::Shift:
            return WasKeyReleased(KeyCode::Shift) || WasKeyReleased(KeyCode::LeftShift) || WasKeyReleased(KeyCode::RightShift);
        case InputModifier::Control:
            return WasKeyReleased(KeyCode::Control) || WasKeyReleased(KeyCode::LeftControl) || WasKeyReleased(KeyCode::RightControl);
        case InputModifier::Alt:
            return WasKeyReleased(KeyCode::Alt) || WasKeyReleased(KeyCode::LeftAlt) || WasKeyReleased(KeyCode::RightAlt);
        case InputModifier::Super:
            return WasKeyReleased(KeyCode::LeftWindows) || WasKeyReleased(KeyCode::RightWindows);
        case InputModifier::LeftShift:
            return WasKeyReleased(KeyCode::LeftShift);
        case InputModifier::RightShift:
            return WasKeyReleased(KeyCode::RightShift);
        case InputModifier::LeftControl:
            return WasKeyReleased(KeyCode::LeftControl);
        case InputModifier::RightControl:
            return WasKeyReleased(KeyCode::RightControl);
        case InputModifier::LeftAlt:
            return WasKeyReleased(KeyCode::LeftAlt);
        case InputModifier::RightAlt:
            return WasKeyReleased(KeyCode::RightAlt);
        case InputModifier::LeftSuper:
            return WasKeyReleased(KeyCode::LeftWindows);
        case InputModifier::RightSuper:
            return WasKeyReleased(KeyCode::RightWindows);
        default:
            return false;
        }
    }

    bool InputManager::IsAnyModifierDown() const
    {
        return IsModifierDown(InputModifier::Shift)
            || IsModifierDown(InputModifier::Control)
            || IsModifierDown(InputModifier::Alt)
            || IsModifierDown(InputModifier::Super);
    }

    // =========================================================================
    // Raw input
    // =========================================================================

    bool InputManager::SetRawInputEnabled(bool bIsEnabled)
    {
        if (m_bIsRawInputEnabled == bIsEnabled)
        {
            return m_bIsRawInputEnabled;
        }

        if (bIsEnabled && !m_bIsRawInputAvailable)
        {
            // Not a failure of the request: the platform simply cannot report the
            // device's own movement, and the cursor-derived delta stays the answer.
            LOG_INFO(kLogTag, "Raw input is not available on this platform; the cursor-derived mouse delta is used instead.");
            return false;
        }

        if (!PlatformMisc::SetRawInputEnabled(m_pCursorWindowHandle, bIsEnabled))
        {
            LOG_ERROR(kLogTag, "The platform refused to {} raw input for the engine window.",
                bIsEnabled ? "enable" : "disable");
            return false;
        }

        m_bIsRawInputEnabled = bIsEnabled;
        LOG_INFO(kLogTag, "Raw input {}.",
            bIsEnabled ? "enabled: the mouse delta is the device's own movement" : "disabled");

        if (!bIsEnabled)
        {
            // Nothing from the device may leak into the next frame.
            m_fRawMouseDeltaX = 0.0f;
            m_fRawMouseDeltaY = 0.0f;
        }
        return true;
    }

    void InputManager::HandleRawMouseMoved(float fDeltaX, float fDeltaY)
    {
        m_fRawMouseDeltaX += fDeltaX;
        m_fRawMouseDeltaY += fDeltaY;
    }

    // =========================================================================
    // Mouse
    // =========================================================================

    bool InputManager::IsMouseButtonDown(int32 nButton) const
    {
        return IsValidButtonIndex(nButton) && m_bMouseButtonDownStates[nButton];
    }

    bool InputManager::WasMouseButtonPressed(int32 nButton) const
    {
        return IsValidButtonIndex(nButton) && m_bMouseButtonPressedEdges[nButton];
    }

    bool InputManager::WasMouseButtonReleased(int32 nButton) const
    {
        return IsValidButtonIndex(nButton) && m_bMouseButtonReleasedEdges[nButton];
    }

    void InputManager::HandleMouseMoved(float fPositionX, float fPositionY)
    {
        // While the cursor is locked the engine puts the pointer back at the centre
        // of the window after every frame, and the system reports that jump like any
        // other movement. It is not one: a move that lands exactly on the place the
        // engine chose is the engine's own doing, so it updates the position without
        // turning anything. A hand does not land on that same pixel by accident, and
        // the next real movement is measured from there in either case.

        // The engine's own recentre is not a movement: a position the engine chose
        // is recognised by the centre it stored, so it updates where the pointer
        // is without turning anything. A hand does not land on that same pixel by
        // accident, and the next real movement is measured from there either way.
        const bool bIsEngineRecentredMove = m_bIsCursorLocked && m_bHasCursorCentre &&
            (static_cast<int32>(fPositionX) == static_cast<int32>(m_fCursorCentreX)) &&
            (static_cast<int32>(fPositionY) == static_cast<int32>(m_fCursorCentreY));

        // A scheduled run's input is the SCHEDULE. A message that matches one of the
        // positions the schedule just posted is that schedule's; while scripted
        // input is active, every other mouse message is the pointer of whoever is
        // at the machine and is dropped - otherwise the same run would produce a
        // different picture depending on where that hand happened to be.
        bool bIsScriptedMove = false;
        if (m_nScriptedPositionCount > 0)
        {
            for (uint32 uOffset = 0; uOffset < m_nScriptedPositionCount; ++uOffset)
            {
                const uint32 uSlot = (m_nScriptedPositionHead + uOffset) % k_nScriptedPositionCount;
                if (static_cast<int32>(fPositionX) == static_cast<int32>(m_vScriptedPositionX[uSlot]) &&
                    static_cast<int32>(fPositionY) == static_cast<int32>(m_vScriptedPositionY[uSlot]))
                {
                    bIsScriptedMove = true;
                    m_nScriptedPositionHead = (uSlot + 1) % k_nScriptedPositionCount;
                    --m_nScriptedPositionCount;
                    break;
                }
            }
        }

        if (m_bIsScriptedMouseInputEnabled && !bIsScriptedMove && !bIsEngineRecentredMove)
        {
            return;
        }

        if (!m_bHasMousePosition)
        {
            m_bHasMousePosition = true;
        }
        else if (!bIsEngineRecentredMove)
        {
            m_fMouseDeltaX += fPositionX - m_fMousePositionX;
            m_fMouseDeltaY += fPositionY - m_fMousePositionY;
        }

        m_fMousePositionX = fPositionX;
        m_fMousePositionY = fPositionY;
    }

    void InputManager::ForgetMousePosition()
    {
        // Only where the pointer WAS is forgotten; the delta already accumulated
        // this frame belongs to whoever read it and is left alone.
        m_bHasMousePosition = false;
    }

    void InputManager::SetScriptedMouseInputEnabled(bool bIsEnabled)
    {
        m_bIsScriptedMouseInputEnabled = bIsEnabled;

        if (!bIsEnabled)
        {
            // Nothing the schedule posted may outlive the schedule.
            m_nScriptedPositionHead = 0;
            m_nScriptedPositionCount = 0;
        }
    }

    void InputManager::ExpectScriptedMousePosition(int32 nClientX, int32 nClientY)
    {
        // A ring, so two steps due in the same frame are both recognised: the
        // oldest expectation is dropped when the ring is full, which can only
        // happen for a frame that owes more steps than the ring has slots.
        if (m_nScriptedPositionCount == k_nScriptedPositionCount)
        {
            m_nScriptedPositionHead = (m_nScriptedPositionHead + 1) % k_nScriptedPositionCount;
            --m_nScriptedPositionCount;
        }

        const uint32 uSlot = (m_nScriptedPositionHead + m_nScriptedPositionCount) % k_nScriptedPositionCount;
        m_vScriptedPositionX[uSlot] = static_cast<float>(nClientX);
        m_vScriptedPositionY[uSlot] = static_cast<float>(nClientY);
        ++m_nScriptedPositionCount;
    }

    void InputManager::HandleMouseButtonPressed(int32 nButton)
    {
        if (!IsValidButtonIndex(nButton))
        {
            return;
        }

        if (!m_bMouseButtonDownStates[nButton])
        {
            m_bMouseButtonDownStates[nButton] = true;
            m_bMouseButtonPressedEdges[nButton] = true;
        }
    }

    void InputManager::HandleMouseButtonReleased(int32 nButton)
    {
        if (!IsValidButtonIndex(nButton))
        {
            return;
        }

        if (m_bMouseButtonDownStates[nButton])
        {
            m_bMouseButtonDownStates[nButton] = false;
            m_bMouseButtonReleasedEdges[nButton] = true;
        }
    }

    void InputManager::HandleMouseScrolled(float fOffsetX, float fOffsetY)
    {
        m_fScrollX += fOffsetX;
        m_fScrollY += fOffsetY;
    }

    // =========================================================================
    // Typed characters
    // =========================================================================

    void InputManager::HandleCharacterTyped(uint32 uCodePoint)
    {
        if (m_nTypedCharacterCount >= k_nTypedCharacterQueueCapacity)
        {
            return;   // Queue full: drop the oldest-style behaviour would lose input, keep simple.
        }

        const uint32 nWriteIndex = (m_nTypedCharacterReadIndex + m_nTypedCharacterCount) % k_nTypedCharacterQueueCapacity;
        m_TypedCharacterQueue[nWriteIndex] = uCodePoint;
        ++m_nTypedCharacterCount;
    }

    bool InputManager::PopTypedCharacter(uint32& outCodePoint)
    {
        if (m_nTypedCharacterCount == 0)
        {
            return false;
        }

        outCodePoint = m_TypedCharacterQueue[m_nTypedCharacterReadIndex];
        m_nTypedCharacterReadIndex = (m_nTypedCharacterReadIndex + 1) % k_nTypedCharacterQueueCapacity;
        --m_nTypedCharacterCount;
        return true;
    }
}
