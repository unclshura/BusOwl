---
name: http-service-testing
description: >-
  Use when writing or changing tests for services that send HTTP requests,
  including enrichment providers, route planners, and Overpass integrations.
---

# HTTP Service Testing

**When to use**: Writing unit tests for services that make HTTP requests.

### Pattern
```csharp
private static HttpClient ClientWithJson(string json, string baseAddress)
{
	var handler = new Mock<HttpMessageHandler>(MockBehavior.Loose);
	handler.Protected()
		.Setup<Task<HttpResponseMessage>>(
			"SendAsync",
			ItExpr.IsAny<HttpRequestMessage>(),
			ItExpr.IsAny<CancellationToken>())
		.ReturnsAsync(new HttpResponseMessage(HttpStatusCode.OK)
		{
			Content = new StringContent(json, Encoding.UTF8, "application/json")
		});

	return new HttpClient(handler.Object) { BaseAddress = new Uri(baseAddress) };
}

[TestMethod]
public async Task ServiceMethod_ParsesJsonCorrectly()
{
	using var http = ClientWithJson("""{ "key": "value" }""", "https://api.example.com/");
	var service = new MyService(http, NullLogger<MyService>.Instance);
	var result = await service.DoSomething();
	Assert.AreEqual("value", result);
}
```

### Key Points
- `HttpClient` delegates requests to its handler; use `Moq.Protected()` to configure `SendAsync` when following this test pattern.
- Return the status, headers, and body the service is expected to process; test non-success statuses and transport failures separately where behavior differs.
- Prefer asserting the request method, URI, and relevant headers/body in addition to the parsed result.
- Dispose the `HttpClient` and any response/content objects owned by the test; use `NullLogger<T>.Instance` when logging is not under test.
- Avoid live network calls in unit tests. Use the existing service constructor and typed-client configuration patterns.
