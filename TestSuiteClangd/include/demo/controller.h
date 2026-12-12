#pragma once

#include <QObject>

namespace demo {

class Sensor;
class Display;

class Controller : public QObject {
    Q_OBJECT

public:
    Controller(Sensor* sensor, Display* display);
    void wire();
    void unwire();

private:
    Sensor* sensor() const;
    Display* display() const;

    Sensor* m_sensor;
    Display* m_display;
};

} // namespace demo
