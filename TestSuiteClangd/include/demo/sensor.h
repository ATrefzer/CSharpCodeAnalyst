#pragma once

#include <QObject>

namespace demo {

class Sensor : public QObject {
    Q_OBJECT

public:
    explicit Sensor(QObject* parent = nullptr);
    void measure();

signals:
    void valueChanged(int value);
    void overloaded(int value);
    void overloaded(double value);

public:
    Q_SIGNAL void calibrated(); // single-declaration signal outside a signals: section

public slots:
    void reset();

private:
    int m_last = 0;
};

} // namespace demo
