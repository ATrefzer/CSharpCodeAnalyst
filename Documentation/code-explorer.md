# Code Explorer

[TOC]

## The idea

Many tools draw the complete graph of a class or a project. You then get a lot of noise that you cannot remove.

The **Code Explorer** works the other way round. It is a canvas on which you place only the code elements you are interested in: an assembly, a class, a single method. From there you follow the relationships step by step. If the graph gets too crowded, you remove what you do not need.

Three steps repeat all the time:

1. **Add** a few code elements.
2. **Explore** their relationships.
3. **Clean up**, so that only the interesting part is left.

You can try things out safely. The canvas only shows a selection of your code: an element you remove from it is still in the model, and **Undo** in the ribbon takes back the last step. The only exception is the **Refactor** menu, which changes the model itself and cannot be undone.

*Note:* This document uses "graph" and "canvas" for the same thing.

![](Images/code-explorer-overview.png)

---

## 1. Add code elements

After an import, the canvas shows your whole solution with all assemblies collapsed. This is a good overview. To look at something specific, click **Clear** in the ribbon and start with an empty canvas.

There are two places to find code elements. Both are in the **Code Structure** panel on the left:

* **Tree View** shows the structure of your solution. Type a name and press **Enter** to filter the tree. Then right-click an element and choose **Add to Code Explorer**, or drag it onto the canvas.
* **Advanced Search** shows a flat list and searches the full path, not only the name. Use it to add several elements at once: tick them and click **Add selected to graph**. The **Query** list at the top also finds the largest types and the most complex methods.

Both use the same search syntax:

| You type | You find |
|---|---|
| `order service` | Both words must match |
| `order | invoice` | One of the words must match |
| `order -test` | `order`, but not `test` |
| `type:class` | Only classes. Also works with `type:method`, `type:interface`, and so on |
| `source:intern` | Only your own code, no external libraries |
| `SC` | Capital letters match the parts of a name, for example `ShoppingCart` |

### Gaps are filled automatically

Suppose a namespace is on the canvas and you add a method from it. The class between the two is missing, so the method would float around without a connection. The Code Explorer therefore adds the class for you.

You can turn this off in the settings (*Automatically fill gaps in hierarchy*).

---

## 2. Explore relationships

### Connect what is already there

Elements you add are not connected yet. Here are three methods, added with the Advanced Search:

![](Images/code-explorer-add.png)

Click **Complete relationships** in the toolbar above the canvas. It adds all relationships between the elements you see. It does not add new elements.

Methods without their class are hard to understand. Click **Complete to containing types** to add the classes and interfaces around them. Now you can see that both calls start in `OnCompleteRelationships`, and that one of them goes to an interface:

![](Images/code-explorer-connected.png)

Three more toolbar buttons connect elements:

* **Complete relationships (deep)** also looks inside the elements. Use it to find out how two classes or two assemblies depend on each other. It adds the members it needs.
* **Find paths between selected** shows how two selected elements are connected, even if the elements in between are not on the canvas yet.
* **Add parents** adds the next level above, for example the class of a method or the namespace of a class.

Most toolbar buttons work on the selected elements. If nothing is selected, they work on the whole canvas.

### Find the neighbours of one element

Right-click an element to find out what it uses, or who uses it. New elements are added to the canvas. Here is the menu of the method `AddToGraph`:

![](Images/code-explorer-context-menu.png)

* **Incoming** answers *"Who uses this?"*
* **Outgoing** answers *"What does this use?"*
* **Explore neighbors** adds both directions.
* **Find inheritance tree** is available for classes, interfaces, structs, and records.

Both submenus offer **All**, **All (deep)**, and every kind of relationship on its own, such as `Calls` or `Implements`. The number in brackets says how many relationships are not on the canvas yet. **All (deep)** includes everything inside the element, for example all methods of a class.

For methods, *Incoming* also contains **Follow incoming Calls (Heuristic)**. It follows the callers all the way up to the entry points. See [Find the call origins of a method](example-find-call-origin.md).

### See what is still missing

Turn on **Missing Edges** in the ribbon. Each type and member then shows small badges with the number of relationships that are not on the canvas yet: incoming on the left, outgoing on the right.

![](Images/code-explorer-missing-edges.png)

---

## 3. Keep the graph readable

A graph is only useful as long as you can read it. These tools help:

* **Collapse a container.** Double-click a class or a namespace to collapse or expand it. The toolbar has buttons to do this for everything at once. The picture below shows the same graph before and after collapsing one class.
* **Focus on a part.** Select a few elements and click **Focus on the selected code elements**. Everything else is removed.
* **Focus on one direction.** Right-click an element and choose **Focus on incoming (deep)** or **Focus on outgoing (deep)**. Only the dependencies that enter or leave this element stay on the canvas.
* **Remove an element.** Right-click it and choose **Remove from Code Explorer**, or select it and press **Delete** to remove it with everything inside.
* **Hide what you do not need.** **Hide** in the ribbon hides kinds of elements or relationships, for example all fields. The status bar shows whether a filter is active.
* **Mark something.** **Toggle flag** in the context menu highlights an element or an edge, so you find it again later.
* **Change the layout.** **Layout** in the ribbon arranges the graph in a different way.

![](Images/code-explorer-collapse.png)

### Large graphs

With more than 200 to 300 visible elements, the graph becomes slow, and nobody can read it anyway. Collapsed elements do not count, only what you see. So if you add many elements at once in the Advanced Search, open the menu next to the **Add selected to graph** button and choose **Add selected to graph (collapsed)**.

The application asks before it draws a very large graph. If drawing still takes too long, open the menu of the **Layout** button in the ribbon and click **Stop**.

---

## 4. Look at the details

Click an element or an edge to see its details in the **Info** panel on the right. For an edge you see the kind of relationship and all places in the code where it occurs. Click a place to open it in your editor.

![](Images/code-explorer-info.png)

The context menu of an element or an edge also offers **Preview code** and **Jump to code**.

---

## Mouse and keyboard

| Action | Effect |
|---|---|
| Drag the background | Move the canvas |
| Mouse wheel | Zoom |
| Click | Select an element and show its details |
| Ctrl + click, Shift + drag | Select several elements |
| Double-click | Collapse or expand |
| Right-click | Open the context menu |
| Ctrl + F | Search in the graph. Esc clears the search |
| ↑ / ↓ | Add outgoing / incoming relationships of the selected elements |
| Page Up / Page Down | The same, but deep |
| Delete | Remove the selected elements with everything inside |
| M | Show or hide the minimap |
| L | New layout |
| F | Fit the graph into the window |

---

## Where to go next

* [Find the call origins of a method](example-find-call-origin.md)
* [Understand how you could split a large class](example-partition-class.md)
* [DSM Tutorial](dsm-tutorial.md): the better view if you want to see the whole system at once
