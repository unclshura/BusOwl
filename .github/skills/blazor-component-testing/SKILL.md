---
name: blazor-component-testing
description: >-
  Use when asked to add or change tests for Razor or Blazor UI components.
  This repository currently has no bUnit test dependency; treat the sample as
  a proposed approach, not an installed project convention.
---

# Blazor Component Testing

**When to use**: Writing tests for Blazor components. Component testing is not currently configured in this repository.

### Recommended Approach (bUnit)
```csharp
// Not yet implemented in this project — here is the recommended pattern:
/*
[TestClass]
public class MyComponentTests
{
	[TestMethod]
	public void Component_DisplaysExpectedContent()
	{
		using var ctx = new TestContext();
		var cut = ctx.RenderComponent<MyComponent>();
		cut.Find("h1").MarkupMatches("<h1>Expected Title</h1>");
	}
}
*/
```

### Key Points
- Add a compatible bUnit package only when component testing is in scope; it is not currently installed in this solution.
- Use `TestContext` to render components and dispose it after each test.
- Register test dependencies through `ctx.Services` and assert rendered behavior, not only component existence.
- Use `cut.Find()` for DOM queries and `cut.InvokeAsync()` for event simulation.
