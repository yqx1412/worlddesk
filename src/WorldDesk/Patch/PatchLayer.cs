using Microsoft.Web.WebView2.Core;

namespace WorldDesk.Patch;

/// <summary>
/// Injects a small script before any page script runs
/// (AddScriptToExecuteOnDocumentCreatedAsync).
/// Each fix can be toggled via PatchOptions.
/// All fixes are on by default; AutoStart and Hide are null by default.
/// </summary>
public sealed class PatchLayer
{
    /// <summary>
    /// Register the patch script on a WebView2 instance.
    /// Call once after the CoreWebView2 is ready, before Navigate().
    /// </summary>
    public static Task ApplyAsync(CoreWebView2 wv, PatchOptions? opts = null)
    {
        opts ??= PatchOptions.Default;
        string script = BuildScript(opts);
        return wv.AddScriptToExecuteOnDocumentCreatedAsync(script);
    }

    /// <summary>
    /// Execute world-specific per-navigation patches (hide selectors, auto-start)
    /// via ExecuteScriptAsync after NavigationCompleted.
    /// Uses a CSS stylesheet injection for hide and a MutationObserver for auto-start
    /// so both survive any subsequent game JS that resets inline styles or body classes.
    /// </summary>
    public static Task ApplyPerNavAsync(CoreWebView2 wv, PatchOptions opts)
    {
        var parts = new List<string>();

        // Inject a <style> tag so hide rules beat any inline style the game may set.
        if (opts.HideSelectors is { Length: > 0 })
        {
            string css = string.Join(", ", opts.HideSelectors
                .Select(s => s.Replace("\\", "\\\\").Replace("'", "\\'")));
            parts.Add($$"""
              (function() {
                var style = document.createElement('style');
                style.textContent = '{{css}} { display: none !important; }';
                (document.head || document.documentElement).appendChild(style);
              })();
            """);
        }

        // Auto-start: watch for the game's ready body class then click the button.
        if (opts.AutoStartClick != null || opts.AutoStartJs != null)
        {
            if (opts.AutoStartClick != null)
            {
                string sel = opts.AutoStartClick.Replace("\\", "\\\\").Replace("'", "\\'");
                parts.Add($$"""
                  (function() {
                    function go() { var e = document.querySelector('{{sel}}'); if (e) e.click(); }
                    if (document.body.classList.contains('m')) { go(); return; }
                    var obs = new MutationObserver(function() {
                      if (document.body.classList.contains('m')) { obs.disconnect(); go(); }
                    });
                    obs.observe(document.body, { attributes: true });
                  })();
                """);
            }
            if (opts.AutoStartJs != null)
            {
                parts.Add(opts.AutoStartJs);
            }
        }

        if (parts.Count == 0) return Task.CompletedTask;
        return wv.ExecuteScriptAsync(string.Join("\n", parts));
    }

    static string BuildScript(PatchOptions o)
    {
        var parts = new List<string>();

        parts.Add("(function() { 'use strict';");
        parts.Add("  window.__worlddesk = { version: 1, playMode: false };");

        // Fake pointer lock
        // requestPointerLock() succeeds at once so worlds that call it on
        // their "Dive in" click work without a real pointer lock.
        if (o.FakePointerLock)
        {
            parts.Add("""
              (function() {
                var _lockedEl = null;
                Element.prototype.requestPointerLock = function() {
                  _lockedEl = this;
                  setTimeout(function() {
                    document.dispatchEvent(new Event('pointerlockchange'));
                  }, 0);
                  return Promise.resolve();
                };
                Object.defineProperty(document, 'pointerLockElement', {
                  get: function() { return _lockedEl; }, configurable: true
                });
                document.exitPointerLock = function() {
                  _lockedEl = null;
                  document.dispatchEvent(new Event('pointerlockchange'));
                };
              })();
            """);
        }

        // Fake fullscreen
        if (o.FakeFullscreen)
        {
            parts.Add("""
              (function() {
                Element.prototype.requestFullscreen = function() {
                  document.dispatchEvent(new Event('fullscreenchange'));
                  return Promise.resolve();
                };
                Object.defineProperty(document, 'fullscreenElement', {
                  get: function() { return document.documentElement; }, configurable: true
                });
                document.exitFullscreen = function() { return Promise.resolve(); };
              })();
            """);
        }

        // Focus guard
        // Prevents focus() / blur() calls stealing focus from the desktop.
        // document.hasFocus() returns true (pages use it to gate animations).
        if (o.FocusGuard)
        {
            parts.Add("""
              (function() {
                HTMLElement.prototype.focus = function() {};
                HTMLElement.prototype.blur  = function() {};
                Object.defineProperty(document, 'hasFocus', {
                  value: function() { return true; }, configurable: true
                });
              })();
            """);
        }

        // Key name fix
        // Re-derives 'code' from 'keyCode' for A-Z, 0-9, and common keys.
        // Backup for the Lively bug (key arrives with wrong or empty code).
        if (o.KeyNameFix)
        {
            parts.Add("""
              (function() {
                var _map = {};
                'ABCDEFGHIJKLMNOPQRSTUVWXYZ'.split('').forEach(function(c) {
                  _map[c.charCodeAt(0)] = 'Key' + c;
                });
                for (var i = 0; i <= 9; i++) _map[48 + i] = 'Digit' + i;
                _map[27] = 'Escape'; _map[32] = 'Space';
                _map[13] = 'Enter';  _map[9]  = 'Tab';
                _map[16] = 'ShiftLeft'; _map[17] = 'ControlLeft'; _map[18] = 'AltLeft';
                _map[37] = 'ArrowLeft'; _map[38] = 'ArrowUp';
                _map[39] = 'ArrowRight';_map[40] = 'ArrowDown';
                var _origAEL = EventTarget.prototype.addEventListener;
                EventTarget.prototype.addEventListener = function(type, fn, opts) {
                  if (type !== 'keydown' && type !== 'keyup' && type !== 'keypress')
                    return _origAEL.call(this, type, fn, opts);
                  _origAEL.call(this, type, function(e) {
                    if (e.code && e.code !== '' && e.code !== 'Unidentified')
                      return fn.call(this, e);
                    var fixed = _map[e.keyCode];
                    if (fixed)
                      Object.defineProperty(e, 'code', { value: fixed, writable: false });
                    fn.call(this, e);
                  }, opts);
                };
              })();
            """);
        }

        // Auto start
        // Clicks a CSS selector or runs a JS snippet after the page loads.
        // Uses window.load + a small delay so the DOM is fully ready.
        if (o.AutoStartClick != null || o.AutoStartJs != null)
        {
            var js = new System.Text.StringBuilder();
            js.AppendLine("(function() {");
            js.AppendLine("  window.addEventListener('load', function() {");
            if (o.AutoStartClick != null)
            {
                string sel = o.AutoStartClick.Replace("\\", "\\\\").Replace("'", "\\'");
                js.AppendLine($"    setTimeout(function() {{");
                js.AppendLine($"      var el = document.querySelector('{sel}');");
                js.AppendLine($"      if (el) el.click();");
                js.AppendLine($"    }}, 800);");
            }
            if (o.AutoStartJs != null)
            {
                js.AppendLine($"    {o.AutoStartJs}");
            }
            js.AppendLine("  });");
            js.AppendLine("})();");
            parts.Add(js.ToString());
        }

        // Hide elements
        // Injects a <style> rule at document-creation time so the selector is
        // hidden before the page renders and cannot be re-shown by JS that resets
        // inline styles (which overrides setProperty but not a stylesheet rule).
        if (o.HideSelectors is { Length: > 0 })
        {
            string cssSelectors = string.Join(", ", o.HideSelectors
                .Select(s => s.Replace("\\", "\\\\").Replace("'", "\\'")));
            // $$"""...""" : single { } are literal JS/CSS braces; {{cssSelectors}} is C# interpolation.
            parts.Add($$"""
              (function() {
                var style = document.createElement('style');
                style.textContent = '{{cssSelectors}} { display: none !important; }';
                (document.head || document.documentElement).appendChild(style);
              })();
            """);
        }

        parts.Add("})();");
        return string.Join("\n", parts);
    }
}

/// <summary>
/// Controls which fixes PatchLayer injects.
/// Build from a world.json patch block via <see cref="PatchOptions.From"/>,
/// or use <see cref="Default"/> for the all-on defaults.
/// </summary>
public sealed record PatchOptions
{
    public bool      FakePointerLock { get; init; } = true;
    public bool      FakeFullscreen  { get; init; } = true;
    public bool      FocusGuard      { get; init; } = true;
    public bool      KeyNameFix      { get; init; } = true;

    /// <summary>CSS selector to click after the page loads (e.g. "#d").</summary>
    public string?   AutoStartClick  { get; init; }

    /// <summary>JS snippet to execute after the page loads.</summary>
    public string?   AutoStartJs     { get; init; }

    /// <summary>CSS selectors to hide on load (e.g. ["#f", "#o"]).</summary>
    public string[]? HideSelectors   { get; init; }

    public static readonly PatchOptions Default = new();

    /// <summary>
    /// Build PatchOptions from a world.json patch block.
    /// Every absent field falls back to its default (all fixes on, no auto-start).
    /// </summary>
    public static PatchOptions From(Library.WorldPatch? patch)
    {
        if (patch == null) return Default;
        return new PatchOptions
        {
            FakePointerLock = patch.FakePointerLock ?? true,
            FakeFullscreen  = patch.FakeFullscreen  ?? true,
            FocusGuard      = patch.FocusGuard      ?? true,
            KeyNameFix      = patch.KeyNameFix      ?? true,
            AutoStartClick  = patch.AutoStart?.Click,
            AutoStartJs     = patch.AutoStart?.Js,
            HideSelectors   = patch.Hide,
        };
    }
}
