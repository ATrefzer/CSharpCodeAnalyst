#include "demo/controller.h"

#include "demo/display.h"
#include "demo/sensor.h"

namespace demo {

Controller::Controller(Sensor* sensor, Display* display)
    : m_sensor(sensor)
    , m_display(display)
{
}

Sensor* Controller::sensor() const
{
    return m_sensor;
}

Display* Controller::display() const
{
    return m_display;
}

void Controller::wire()
{
    // Getter calls as sender and receiver, member pointers as signal and slot.
    connect(sensor(), &Sensor::valueChanged, display(), &Display::showValue);

    // Lambda slot: calls inside the lambda stay ordinary edges.
    connect(m_sensor, &Sensor::valueChanged, this, [this](int) { m_display->refresh(); });

    // Signal-to-signal forwarding.
    connect(m_sensor, &Sensor::valueChanged, m_display, &Display::forwarded);

    // External signal (declared in Qt): no Handles edge, but the slot is still not "called".
    connect(m_sensor, &QObject::destroyed, m_display, &Display::onSensorDestroyed);

    // Overloaded signal selected with qOverload.
    connect(m_sensor, qOverload<int>(&Sensor::overloaded), m_display, &Display::showValue);

    // Three arguments: free function as the slot.
    connect(m_sensor, &Sensor::calibrated, &logCalibration);

    // A genuine direct call in the same method as the connects.
    m_display->showValue(0);
}

void Controller::unwire()
{
    disconnect(m_sensor, &Sensor::valueChanged, m_display, &Display::showValue);
}

} // namespace demo
