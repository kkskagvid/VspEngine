#pragma once

#include "Core/Events/Event.h"

namespace Vsp
{
    class WindowCloseEvent : public Event
    {
    public:
        WindowCloseEvent() {};

        EVENT_CLASS_TYPE(WindowClose)
        EventCategory GetCategory() const override
        {
            return EventCategory::Application;
        }
    };

    class WindowResizeEvent : public Event
    {
    public:
        WindowResizeEvent(int w, int h) : width(w), height(h) {}

        int width;
        int height;

        EVENT_CLASS_TYPE(WindowResize)
        EventCategory GetCategory() const override
        {
            return EventCategory::Application;
        }
    };

    class WindowMoveEvent : public Event
    {
    public:
        WindowMoveEvent(int x, int y) : positionX(x), positionY(y) {}

        int positionX;
        int positionY;

        EVENT_CLASS_TYPE(WindowMove)
        EventCategory GetCategory() const override
        {
            return EventCategory::Application;
        }
    };

    class WindowFocusEvent : public Event
    {
    public:
        WindowFocusEvent(bool focused) : isFocused(focused) {}

        bool isFocused;

        EVENT_CLASS_TYPE(WindowFocus)
        EventCategory GetCategory() const override
        {
            return EventCategory::Application;
        }
    };
}
