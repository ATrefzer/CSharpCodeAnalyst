#include "demo/display.h"

namespace demo {

Display::Display(QObject* parent)
    : QObject(parent)
{
}

void Display::refresh()
{
}

void Display::showValue(int value)
{
    emit forwarded(value);
}

void Display::onSensorDestroyed()
{
    refresh();
}

void logCalibration()
{
}

} // namespace demo
