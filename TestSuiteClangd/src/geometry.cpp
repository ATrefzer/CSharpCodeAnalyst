#include "demo/geometry.h"

#include <algorithm>
#include <functional>
#include <thread>

namespace geo {

int g_counter = 0;

Point::Point()
    : Point(0, 0)
{
}

Point::Point(int x, int y)
    : m_x(x)
    , m_y(y)
{
}

Point Point::origin()
{
    return Point(0, 0);
}

Point* Point::create(int x, int y)
{
    return new Point(x, y);
}

int Point::length() const
{
    return m_x + m_y;
}

Color Point::color() const
{
    return m_x > 0 ? Red : Green;
}

Point makePoint()
{
    return Point(3, 4);
}

int Square::area() const
{
    return 4;
}

Point3::Point3()
    : Point(1, 2)
{
}

int Palette::capacity() const
{
    return MaxColors;
}

template <>
void Cache<Point>::reset()
{
    g_counter = 0;
}

void Sorter::sort(PointList& points, Point pivot)
{
    struct ByLength {
        Point pivot;

        bool operator()(const Point& a, const Point& b) const
        {
            return a.length() < b.length();
        }
    };

    std::sort(points.begin(), points.end(), ByLength { pivot });
}

void Worker::run()
{
    ++g_counter;
}

void Worker::start()
{
    std::thread thread(&Worker::run, this);
    thread.join();

    std::function<void()> callback = std::bind(&Worker::run, this);
    callback();
}

void onEvent()
{
    ++g_counter;
}

void registerCallback(void (*callback)())
{
    callback();
}

int useEverything(const PointList& points, PointPtr owned)
{
    registerCallback(&onEvent);

    Packet packet {};
    packet.raw = 1;

    Mode mode = Mode::Fast;
    Palette palette;
    int total = palette.capacity() + Palette::MaxColors + packet.raw;
    if (mode == Mode::Slow) {
        total += Blue;
    }

    total += Codec<Box<int>>::put(Box<int> { 3 });
    total += Codec<std::pair<int, double>>::put({ 1, 2.0 });

    Cache<Point> cache;
    cache.reset();

    return total + static_cast<int>(points.size()) + owned->length();
}

} // namespace geo
