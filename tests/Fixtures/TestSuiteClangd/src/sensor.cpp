#include "demo/sensor.h"

namespace demo {

Sensor::Sensor(QObject* parent)
    : QObject(parent)
{
}

void Sensor::measure()
{
    ++m_last;
    emit valueChanged(m_last);
    overloaded(1.5); // emitting without the emit keyword
    emit calibrated();
}

void Sensor::reset()
{
    m_last = 0;
}

} // namespace demo
