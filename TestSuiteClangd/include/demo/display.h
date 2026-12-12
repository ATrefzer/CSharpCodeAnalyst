#pragma once

#include <QObject>

namespace demo {

class Display : public QObject {
    Q_OBJECT

public:
    explicit Display(QObject* parent = nullptr);
    void refresh();

public slots:
    void showValue(int value);
    void onSensorDestroyed();

signals:
    void forwarded(int value);
};

void logCalibration(); // free function used as a slot

} // namespace demo
