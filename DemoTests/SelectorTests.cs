using System.Globalization;
using System.Text;
using System.Text.Json;
using Bunit;
using Demo.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace DemoTests;

public sealed class SelectorTests
{
    private BunitContext _context = null!;

    [SetUp]
    public void CreateContext()
    {
        _context = new BunitContext();
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [TearDown]
    public async Task DisposeContext() => await _context.DisposeAsync();

    [Test]
    public void Workspace_uses_DotNetLab_heading_and_accessible_query_label()
    {
        var component = _context.Render<Selector>();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(component.Find("h1").TextContent, Does.Contain("JSON Playground"));
            Assert.That(component.Find("label[for='selector-input']").TextContent, Is.EqualTo("Query"));
        }
    }

    [Test]
    public async Task Evaluates_the_latest_json_input_after_rapid_edits()
    {
        var component = _context.Render<Selector>();
        var pendingInputs = new List<Task>();
        await component.InvokeAsync(() =>
        {
            pendingInputs.Add(component.Find("#json-input").InputAsync(new ChangeEventArgs { Value = "{" }));
            pendingInputs.Add(component.Find("#json-input").InputAsync(new ChangeEventArgs { Value = "{\"name\":1}" }));
            pendingInputs.Add(component.Find("#json-input").InputAsync(new ChangeEventArgs { Value = "{\"name\":2}" }));
        });
        await Task.WhenAll(pendingInputs);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(component.Find("#result-output").TextContent, Does.Contain("2"));
            Assert.That(component.Find(".validity").ClassList, Does.Contain("valid"));
        }
    }

    [TestCase("{")]
    [TestCase("""{"name":"\uD800"}""")]
    [TestCase("""{"\uD800":1}""")]
    public async Task Recovers_after_invalid_json_is_corrected(string invalidJson)
    {
        var component = _context.Render<Selector>();
        await component.Find("#json-input").InputAsync(new ChangeEventArgs { Value = invalidJson });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(component.Find("#result-output").ClassList, Does.Contain("output-error"));
            Assert.That(component.Find(".validity").ClassList, Does.Contain("invalid"));
        }

        await component.Find("#json-input").InputAsync(new ChangeEventArgs { Value = "42" });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(component.Find("#result-output").TextContent, Is.EqualTo("42"));
            Assert.That(component.Find("#result-output").ClassList, Does.Not.Contain("output-error"));
        }
    }

    [Test]
    public async Task Query_edits_evaluate_the_current_json()
    {
        var component = _context.Render<Selector>();
        await component.Find("#json-input").InputAsync(new ChangeEventArgs { Value = "{\"first name\":\"Alice\",\"age\":30}" });
        await component.Find("#selector-input").InputAsync(new ChangeEventArgs { Value = "$['first name']" });

        Assert.That(component.Find("#result-output").TextContent, Is.EqualTo("\"Alice\""));
    }

    [Test]
    public async Task Formatting_input_preserves_minified_result_and_displayed_byte_count()
    {
        var component = _context.Render<Selector>();
        await component.Find("#json-input").InputAsync(new ChangeEventArgs { Value = "{\"name\":\"Åsa\",\"items\":[1,2]}" });
        await component.Find("button[title='Minify result']").ClickAsync(new MouseEventArgs());
        var result = component.Find("#result-output").TextContent;
        await component.Find("button[title='Format JSON']").ClickAsync(new MouseEventArgs());
        var expectedBytes = Encoding.UTF8.GetByteCount(result).ToString("#,0", CultureInfo.InvariantCulture);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(component.Find("#result-output").TextContent, Is.EqualTo(result));
            Assert.That(component.Find("#output-gutter").TextContent.Trim(), Is.EqualTo("1"));
            Assert.That(component.FindAll(".panel-header")[1].TextContent, Does.Contain($"{expectedBytes} bytes"));
        }
    }

    [Test]
    public async Task Formatting_and_tree_view_preserve_exact_numbers()
    {
        var component = _context.Render<Selector>();
        await component.Find("#json-input").InputAsync(new ChangeEventArgs { Value = "{\"number\":0.123456789012345678901234567891}" });
        await component.Find("button[title='Format result']").ClickAsync(new MouseEventArgs());

        Assert.That(component.Find("#result-output").TextContent, Does.Contain("0.123456789012345678901234567891"));

        await component.FindAll(".btn-group button")[1].ClickAsync(new MouseEventArgs());

        Assert.That(component.Find("#result-output").TextContent, Does.Contain("0.123456789012345678901234567891"));
    }

    [TestCase("""{"name":"Åsa","items":[1,2]}""")]
    [TestCase("""{"<tag>":"å🌍\n<&\"","numbers":[1e400,-3.14],"values":[true,null,{}]}""")]
    public async Task Formatted_result_metadata_matches_the_rendered_text(string json)
    {
        var component = _context.Render<Selector>();
        await component.Find("#json-input").InputAsync(new ChangeEventArgs { Value = json });
        var renderedText = component.Find("#result-output").TextContent;
        var expectedBytes = Encoding.UTF8.GetByteCount(renderedText).ToString("#,0", CultureInfo.InvariantCulture);
        var expectedLineCount = renderedText.AsSpan().Count('\n') + 1;
        using var expectedJson = JsonDocument.Parse(json);
        using var actualJson = JsonDocument.Parse(renderedText);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(JsonElement.DeepEquals(expectedJson.RootElement, actualJson.RootElement), Is.True);
            Assert.That(component.FindAll(".panel-header")[1].TextContent, Does.Contain($"{expectedBytes} bytes"));
            Assert.That(component.Find("#output-gutter").TextContent.TrimEnd().AsSpan().Count('\n') + 1, Is.EqualTo(expectedLineCount));
        }
    }

    [TestCase("42")]
    [TestCase("null")]
    [TestCase("{}")]
    [TestCase("[]")]
    public async Task Tree_view_shows_scalar_and_empty_roots(string json)
    {
        var component = _context.Render<Selector>();
        await component.Find("#json-input").InputAsync(new ChangeEventArgs { Value = json });
        await component.FindAll(".btn-group button")[1].ClickAsync(new MouseEventArgs());

        Assert.That(component.Find("#result-output").TextContent, Does.StartWith($"$ = {json}"));
    }

    [Test]
    public async Task Generated_results_can_exceed_the_input_depth_limit()
    {
        var nestedArrays = new string('[', 63) + "0" + new string(']', 63);
        var component = _context.Render<Selector>();
        await component.Find("#json-input").InputAsync(new ChangeEventArgs { Value = "{\"x\":" + nestedArrays + "}" });
        await component.Find("#selector-input").InputAsync(new ChangeEventArgs { Value = "$..[value:x]" });
        var expected = "[{\"value\":" + nestedArrays + "}]";
        await component.Find("button[title='Minify result']").ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(component.Find("#result-output").ClassList, Does.Not.Contain("output-error"));
            Assert.That(component.Find("#result-output").TextContent, Is.EqualTo(expected));
        }

        await component.Find("button[title='Format result']").ClickAsync(new MouseEventArgs());
        using var document = JsonDocument.Parse(component.Find("#result-output").TextContent, new JsonDocumentOptions { MaxDepth = 1000 });

        Assert.That(document.RootElement[0].GetProperty("value").GetRawText().Count(character => character is '['), Is.EqualTo(63));

        await component.FindAll(".btn-group button")[1].ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(component.Find("#result-output").TextContent, Does.Contain("$[0].value[0]"));
            Assert.That(component.Find("#result-output").ClassList, Does.Not.Contain("output-error"));
        }
    }

    [Test]
    public async Task Selecting_a_sample_cancels_pending_input_evaluation()
    {
        var component = _context.Render<Selector>();
        var pendingInput = Task.CompletedTask;
        await component.InvokeAsync(() =>
        {
            pendingInput = component.Find("#json-input").InputAsync(new ChangeEventArgs { Value = "{" });
            component.Find("#example-select").Change("Entire document");
        });
        await pendingInput;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(component.Find("#result-output").TextContent, Does.Contain("Junie"));
            Assert.That(component.Find("#result-output").ClassList, Does.Not.Contain("output-error"));
        }
    }

    [Test]
    public async Task Disposing_the_component_cancels_pending_evaluation()
    {
        var component = _context.Render<Selector>();
        var pendingInput = component.Find("#json-input").InputAsync(new ChangeEventArgs { Value = "{}" });
        await _context.DisposeComponentsAsync();

        Assert.That(async () => await pendingInput, Throws.Nothing);
    }

    [TestCase("Copy query")]
    [TestCase("Paste JSON")]
    public async Task Clipboard_failures_preserve_the_current_input_and_result(string buttonTitle)
    {
        _context.JSInterop.Setup<bool>("clipboardCopy.copyText", invocation => invocation.Arguments.Count is 1).SetException(new JSException("Clipboard unavailable"));
        _context.JSInterop.Setup<string?>("clipboardCopy.readText").SetException(new JSException("Clipboard unavailable"));
        var component = _context.Render<Selector>();
        await component.Find("#json-input").InputAsync(new ChangeEventArgs { Value = "42" });
        await component.Find($"button[title='{buttonTitle}']").ClickAsync(new MouseEventArgs());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(component.Find("#json-input").GetAttribute("value"), Is.EqualTo("42"));
            Assert.That(component.Find("#result-output").TextContent, Is.EqualTo("42"));
            Assert.That(component.Find($"button[title='{buttonTitle}']").ClassList, Does.Not.Contain("copied"));
        }
    }

    [Test]
    public async Task Gutter_registration_recovers_after_a_javascript_failure()
    {
        var registration = _context.JSInterop.SetupVoid("lineNumbers.register", invocation => invocation.Arguments.Count is 2);
        registration.SetException(new JSException("Line numbers unavailable"));
        var component = _context.Render<Selector>();
        registration.SetVoidResult();
        await component.Find("#json-input").InputAsync(new ChangeEventArgs { Value = "42" });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(component.Find("#result-output").TextContent, Is.EqualTo("42"));
            Assert.That(registration.Invocations.Any(invocation => invocation.Arguments[0] is "result-output"), Is.True);
        }
    }

    [TestCase("Copy query")]
    [TestCase("Paste JSON")]
    public async Task Repeated_clipboard_actions_keep_the_latest_indicator_active(string buttonTitle)
    {
        _context.JSInterop.Setup<bool>("clipboardCopy.copyText", invocation => invocation.Arguments.Count is 1).SetResult(true);
        _context.JSInterop.Setup<string?>("clipboardCopy.readText").SetResult("{\"value\":42}");
        var component = _context.Render<Selector>();
        var pendingActions = new List<Task>();
        await component.InvokeAsync(() =>
        {
            for (var actionIndex = 0; actionIndex < 3; actionIndex++)
            {
                pendingActions.Add(component.Find($"button[title='{buttonTitle}']").ClickAsync(new MouseEventArgs()));
            }
        });
        await Task.WhenAll(pendingActions.Take(2)).WaitAsync(TimeSpan.FromSeconds(5));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(pendingActions[2].IsCompleted, Is.False);
            Assert.That(component.Find($"button[title='{buttonTitle}']").ClassList, Does.Contain("copied"));
        }

        await pendingActions[2].WaitAsync(TimeSpan.FromSeconds(5));

        Assert.That(component.Find($"button[title='{buttonTitle}']").ClassList, Does.Not.Contain("copied"));
    }

    [TestCase("Copy query")]
    [TestCase("Paste JSON")]
    public async Task Disposing_the_component_cancels_pending_clipboard_actions(string buttonTitle)
    {
        _context.JSInterop.Setup<bool>("clipboardCopy.copyText", invocation => invocation.Arguments.Count is 1).SetResult(true);
        _context.JSInterop.Setup<string?>("clipboardCopy.readText").SetResult("{\"value\":42}");
        var component = _context.Render<Selector>();
        var pendingActions = new List<Task>();
        await component.InvokeAsync(() =>
        {
            for (var actionIndex = 0; actionIndex < 3; actionIndex++)
            {
                pendingActions.Add(component.Find($"button[title='{buttonTitle}']").ClickAsync(new MouseEventArgs()));
            }
        });
        await _context.DisposeComponentsAsync();

        Assert.That(async () => await Task.WhenAll(pendingActions).WaitAsync(TimeSpan.FromSeconds(5)), Throws.Nothing);
    }
}
