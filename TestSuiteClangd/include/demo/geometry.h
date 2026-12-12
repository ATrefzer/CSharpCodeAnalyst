#pragma once

#include <memory>
#include <utility>
#include <vector>

// Plain C++ constructs whose clangd representation is easy to get wrong. Each comment names what the
// converter has to cope with; ClangdFixtureApprovalTests pins the result.

namespace geo {

enum Color { Red, Green, Blue }; // unscoped: clangd's Scope of Red is 'geo::', not 'geo::Color::'
enum class Mode { Fast, Slow };   // scoped: Scope of Fast is 'geo::Mode::'

class Point {
public:
    Point();             // delegates to Point(int, int)
    Point(int x, int y);
    static Point origin(); // factory that constructs its own type
    static Point* create(int x, int y);
    int length() const;
    Color color() const;

private:
    int m_x;
    int m_y;
};

class Point3 : public Point {
public:
    Point3(); // calls the base constructor: Calls, but no Creates

private:
    int m_z = 0;
};

Point makePoint(); // constructs a Point outside the class: Calls + Creates

class Shape {
public:
    virtual ~Shape() = default;
    virtual int area() const = 0;
};

class Square : public Shape {
public:
    int area() const override; // OverriddenBy relation
};

class Palette {
public:
    enum { MaxColors = 8 }; // anonymous enum inside a class: no symbol of its own
    int capacity() const;
};

struct Packet {
    union { // anonymous union: its members are accessed through Packet
        int raw;
        float value;
    };
};

template <class T>
struct Box {
    T content;
};

template <class T>
struct Codec { // primary template
    static int put(const T& value);
};

template <class S>
struct Codec<Box<S>> { // partial specialization: members' Scope says Box<type-parameter-0-0>
    static int put(const Box<S>& value);
};

template <class K, class V>
struct Codec<std::pair<K, V>> { // partial specialization with two parameters
    static int put(const std::pair<K, V>& value);
};

template <class T>
int Codec<T>::put(const T&)
{
    return 1;
}

template <class S>
int Codec<Box<S>>::put(const Box<S>& value)
{
    return Codec<S>::put(value.content);
}

template <class K, class V>
int Codec<std::pair<K, V>>::put(const std::pair<K, V>& value)
{
    return Codec<K>::put(value.first) + Codec<V>::put(value.second);
}

template <class T>
class Cache {
public:
    void reset() {}
};

template <>
void Cache<Point>::reset(); // explicitly specialized member function: no class symbol for Cache<Point>

using PointList = std::vector<Point>;    // alias declaration
typedef std::unique_ptr<Point> PointPtr; // typedef

class Sorter {
public:
    void sort(PointList& points, Point pivot); // declares a local class in its body
};

class Worker {
public:
    void run();
    void start(); // passes &Worker::run without calling it
};

void onEvent(); // free function used as a callback
void registerCallback(void (*callback)());
int useEverything(const PointList& points, PointPtr owned);

extern int g_counter; // namespace-scope variable

} // namespace geo
