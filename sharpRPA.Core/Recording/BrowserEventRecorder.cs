using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Playwright;

namespace sharpRPA.Core.Recording
{
    /// <summary>
    /// Captures browser interactions by injecting a small listener into every page and
    /// forwarding the events to an <see cref="IRecordingSink"/>. Only stable, replayable
    /// actions are emitted (click, text change, navigation); password values are never sent.
    /// </summary>
    public sealed class BrowserEventRecorder : IDisposable
    {
        public const string BindingName = "__sharprpaRecord";

        private readonly object sync = new object();
        private readonly IPage page;
        private readonly IRecordingSink sink;
        private string lastUrl;
        private bool disposed;

        private BrowserEventRecorder(IPage page, IRecordingSink sink)
        {
            this.page = page;
            this.sink = sink;
            lastUrl = page.Url;
        }

        public static async Task<BrowserEventRecorder> AttachAsync(IPage page, IRecordingSink sink)
        {
            if (page == null)
            {
                throw new ArgumentNullException(nameof(page));
            }

            var recorder = new BrowserEventRecorder(page, sink ?? NullRecordingSink.Instance);

            await page.ExposeBindingAsync<string>(BindingName, (source, payload) => recorder.OnBrowserEvent(payload));

            // AddInitScript covers later navigations; EvaluateAsync covers the current document.
            await page.AddInitScriptAsync(RecorderScript);
            try
            {
                await page.EvaluateAsync(RecorderScript);
            }
            catch (PlaywrightException)
            {
                // a page that is already navigating will pick the script up via AddInitScript
            }

            page.FrameNavigated += recorder.OnFrameNavigated;
            return recorder;
        }

        public static RecordedAction FromPayload(string payload)
        {
            if (string.IsNullOrWhiteSpace(payload))
            {
                return null;
            }

            try
            {
                using (var document = JsonDocument.Parse(payload))
                {
                    var root = document.RootElement;
                    if (root.ValueKind != JsonValueKind.Object)
                    {
                        return null;
                    }

                    var action = new RecordedAction
                    {
                        ActionType = ReadString(root, "actionType"),
                        Target = ReadString(root, "target"),
                        Value = ReadString(root, "value"),
                        Timestamp = DateTimeOffset.Now
                    };

                    if (string.IsNullOrWhiteSpace(action.ActionType) || string.IsNullOrWhiteSpace(action.Target))
                    {
                        return null;
                    }

                    if (root.TryGetProperty("metadata", out var metadata) && (metadata.ValueKind == JsonValueKind.Object))
                    {
                        foreach (var property in metadata.EnumerateObject())
                        {
                            if (property.Value.ValueKind == JsonValueKind.String)
                            {
                                action.Metadata[property.Name] = property.Value.GetString();
                            }
                            else if (property.Value.ValueKind == JsonValueKind.True)
                            {
                                action.Metadata[property.Name] = "true";
                            }
                            else if (property.Value.ValueKind == JsonValueKind.False)
                            {
                                action.Metadata[property.Name] = "false";
                            }
                        }
                    }

                    return action;
                }
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private void OnBrowserEvent(string payload)
        {
            var action = FromPayload(payload);
            if (action == null)
            {
                return;
            }

            lock (sync)
            {
                if (disposed)
                {
                    return;
                }
            }

            sink.Record(action);
        }

        private void OnFrameNavigated(object sender, IFrame frame)
        {
            if ((frame == null) || (frame != page.MainFrame))
            {
                return;
            }

            var url = frame.Url;
            if (string.IsNullOrWhiteSpace(url)
                || url == "about:blank"
                || string.Equals(url, lastUrl, StringComparison.Ordinal))
            {
                return;
            }

            lock (sync)
            {
                if (disposed)
                {
                    return;
                }

                lastUrl = url;
            }

            sink.Record(new RecordedAction
            {
                ActionType = "navigate",
                Target = url,
                Metadata = new Dictionary<string, string>
                {
                    ["kind"] = "url",
                    ["pageUrl"] = url
                }
            });
        }

        private static string ReadString(JsonElement root, string property)
        {
            return root.TryGetProperty(property, out var value) && (value.ValueKind == JsonValueKind.String)
                ? value.GetString()
                : null;
        }

        public void Dispose()
        {
            lock (sync)
            {
                if (disposed)
                {
                    return;
                }

                disposed = true;
            }

            page.FrameNavigated -= OnFrameNavigated;
        }

        /// <summary>
        /// Injected into the page. It is deliberately dependency-free and de-duplicates
        /// itself so it can run both on the current document and on future navigations.
        /// </summary>
        internal const string RecorderScript = @"
(() => {
  if (window.__sharprpaRecorderInstalled) { return; }
  window.__sharprpaRecorderInstalled = true;

  function cssEscape(value) {
    if (window.CSS && CSS.escape) { return CSS.escape(value); }
    return String(value).replace(/[^a-zA-Z0-9_-]/g, '\\$&');
  }

  function locate(el) {
    if (!el || el.nodeType !== 1) { return null; }
    var testid = el.getAttribute('data-testid');
    if (testid) {
      return { selector: '[data-testid=""' + testid.replace(/""/g, '\\""') + '""]', selectorKind: 'testid' };
    }
    if (el.id) {
      return { selector: '#' + cssEscape(el.id), selectorKind: 'id' };
    }
    var name = el.getAttribute('name');
    if (name) {
      return { selector: name, selectorKind: 'name' };
    }
    if (el.tagName === 'A' && el.getAttribute('href')) {
      return { selector: 'a[href=""' + el.getAttribute('href').replace(/""/g, '\\""') + '""]', selectorKind: 'css' };
    }
    var parts = [];
    var node = el;
    while (node && node.nodeType === 1 && parts.length < 6) {
      var part = node.tagName.toLowerCase();
      if (node.id) {
        parts.unshift('#' + cssEscape(node.id));
        break;
      }
      var parent = node.parentElement;
      if (parent) {
        var siblings = Array.prototype.filter.call(parent.children, function (child) {
          return child.tagName === node.tagName;
        });
        if (siblings.length > 1) {
          part += ':nth-of-type(' + (siblings.indexOf(node) + 1) + ')';
        }
      }
      parts.unshift(part);
      node = node.parentElement;
    }
    return { selector: parts.join(' > '), selectorKind: 'css' };
  }

  function emit(actionType, el, value) {
    try {
      var loc = locate(el);
      if (!loc) { return; }
      var sensitive = el.type === 'password';
      var metadata = {
        selector: loc.selector,
        selectorKind: loc.selectorKind,
        kind: 'ui_element',
        pageUrl: location.href,
        tag: el.tagName ? el.tagName.toLowerCase() : null
      };
      if (sensitive) { metadata.sensitive = true; }
      window.__sharprpaRecord(JSON.stringify({
        actionType: actionType,
        target: loc.selector,
        value: sensitive ? null : (value == null ? null : String(value)),
        metadata: metadata
      }));
    } catch (e) { }
  }

  document.addEventListener('click', function (event) { emit('click', event.target, null); }, true);
  document.addEventListener('change', function (event) {
    var el = event.target;
    if (!el) { return; }
    if (el.tagName === 'SELECT') { emit('select', el, el.value); return; }
    if (el.tagName === 'INPUT' || el.tagName === 'TEXTAREA') { emit('type', el, el.value); }
  }, true);
})();";
    }
}
