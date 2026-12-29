# Finding the origin of a method call

Note that this function is only a heuristic since we can determine the exact behavior only at runtime.

> The screenshots show an older version of the application. The menus and colours look a little different today.

#### Example ####

You want to understand what code may break if you modify the method *LogOrderCompletion*

You start from the method *LogOrderCompletion* and choose **Incoming → Follow incoming Calls (Heuristic)** in the context menu.

![](Images/example-start.png)



The resulting graph shows you the dependencies that lead to *LogOrderCompletion*.

There are only the directly involved code elements shown. It is often easier to understand if we see the containing classes. We can add these with the **Complete to containing types** button in the toolbar above the graph.



![](Images/example-call-graph2.png)



Now the picture is more complete.



![](Images/example-compile-time-dependencies2.png)

However, the directions of the dependencies make it difficult to follow an incoming path. This is because interfaces invert the compile-time dependencies. To make the graph more straightforward to understand, you can click the **Show Flow** button in the **Code Explorer** tab of the ribbon. 



![](Images/ribbon-flow.png)



This mode "reverts" some of the dependencies to mimic the information flow instead of compile-time dependencies.



![](Images/example-information-flow2.png)

The graph now lets you see more clearly where the call chain originates from (**Main** at the bottom of the image).

**Main** → **ProcessMultipleOrders** → **OrderProcessor** → **OnOrderCompleted** → 
**OrderCompleted event** → **OrderEventHandler** → **LogOrderCompletion**



The result is not always this straightforward. But in many cases, the **Show Flow** visualization helps to grasp the graph.
