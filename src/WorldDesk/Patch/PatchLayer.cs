using Microsoft.Web.WebView2.Core;
using System.Text.Json;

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
    /// Returns the script ID so the caller can remove and re-register on
    /// settings changes (detail level, FPS cap).
    /// Call once after CoreWebView2 is ready, before Navigate().
    /// </summary>
    public static async Task<string> ApplyAsync(CoreWebView2 wv, PatchOptions? opts = null)
    {
        opts ??= PatchOptions.Default;
        string script = BuildScript(opts);
        return await wv.AddScriptToExecuteOnDocumentCreatedAsync(script);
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
                parts.Add(opts.AutoStartJs);
        }

        if (parts.Count == 0) return Task.CompletedTask;
        return wv.ExecuteScriptAsync(string.Join("\n", parts));
    }

    /// <summary>
    /// Registers a key-remap script on the WebView2 instance (runs at document creation).
    /// remapTable maps userDomCode → originalDomCode, e.g. "KeyW" → "KeyR".
    /// Returns the script ID so it can be removed later.
    /// </summary>
    public static Task<string> ApplyKeyRemapAsync(CoreWebView2 wv,
        Dictionary<string, string> remapTable)
    {
        string json = JsonSerializer.Serialize(remapTable);
        string script = $$"""
            (function(){
              var remap={{json}};
              if(!Object.keys(remap).length)return;
              function patch(e){
                var target=remap[e.code];
                if(!target)return;
                Object.defineProperty(e,'code',{get:function(){return target;},configurable:true});
                var k=target.startsWith('Key')?target[3]:target;
                Object.defineProperty(e,'key',{get:function(){return k;},configurable:true});
              }
              document.addEventListener('keydown',patch,true);
              document.addEventListener('keyup',patch,true);
            })();
            """;
        return wv.AddScriptToExecuteOnDocumentCreatedAsync(script);
    }

    // ── Script builder ────────────────────────────────────────────────────────

    internal static string BuildScript(PatchOptions o)
    {
        var parts = new List<string>();

        parts.Add("(function() { 'use strict';");

        // worlddesk host object – includes detail so worlds can read it.
        parts.Add($"  window.__worlddesk = {{ version: 1, playMode: false, detail: '{o.Detail}' }};");

        // Fake pointer lock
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

        // Auto start (document-creation phase – belt-and-suspenders alongside ApplyPerNavAsync)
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
                js.AppendLine($"    {o.AutoStartJs}");
            js.AppendLine("  });");
            js.AppendLine("})();");
            parts.Add(js.ToString());
        }

        // Hide elements
        if (o.HideSelectors is { Length: > 0 })
        {
            string cssSelectors = string.Join(", ", o.HideSelectors
                .Select(s => s.Replace("\\", "\\\\").Replace("'", "\\'")));
            parts.Add($$"""
              (function() {
                var style = document.createElement('style');
                style.textContent = '{{cssSelectors}} { display: none !important; }';
                (document.head || document.documentElement).appendChild(style);
              })();
            """);
        }

        // FPS cap: override requestAnimationFrame to skip frames that arrive too fast.
        // FpsCap == 0 means uncapped – skip injection entirely.
        if (o.FpsCap > 0)
        {
            parts.Add($$"""
              (function() {
                var _fps = {{o.FpsCap}}, _iv = 1000 / _fps, _last = -Infinity;
                var _orig = window.requestAnimationFrame.bind(window);
                window.requestAnimationFrame = function(cb) {
                  return _orig(function(ts) {
                    if (ts - _last >= _iv - 1) { _last = ts; cb(ts); }
                    else window.requestAnimationFrame(cb);
                  });
                };
              })();
            """);
        }

        parts.Add("})();");
        return string.Join("\n", parts);
    }
}

/// <summary>
/// Controls which fixes PatchLayer injects, plus detail level and FPS cap.
/// Build from a world.json patch block via <see cref="From"/>,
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
    /// <summary>CSS selectors to hide on load.</summary>
    public string[]? HideSelectors   { get; init; }

    /// <summary>"low", "medium", or "high" – set on window.__worlddesk.detail.</summary>
    public string    Detail          { get; init; } = "high";
    /// <summary>Target FPS for the rAF throttler.  0 = uncapped (no throttler injected).</summary>
    public int       FpsCap          { get; init; } = 60;

    public static readonly PatchOptions Default = new();

    /// <summary>
    /// Build PatchOptions from a world.json patch block and optional app settings.
    /// Every absent field falls back to its default (all fixes on, no auto-start).
    /// <paramref name="trusted"/> must be true for <see cref="AutoStartJs"/> to be
    /// applied; built-in worlds are trusted, user-imported worlds are not.
    /// </summary>
    public static PatchOptions From(Library.WorldPatch? patch,
                                    Library.Settings?   settings = null,
                                    bool                trusted  = false)
    {
        return new PatchOptions
        {
            FakePointerLock = patch?.FakePointerLock ?? true,
            FakeFullscreen  = patch?.FakeFullscreen  ?? true,
            FocusGuard      = patch?.FocusGuard      ?? true,
            KeyNameFix      = patch?.KeyNameFix      ?? true,
            AutoStartClick  = patch?.AutoStart?.Click,
            // AutoStartJs executes arbitrary JS via AddScriptToExecuteOnDocumentCreated.
            // Only allow it for built-in (trusted) worlds; strip it for user imports.
            AutoStartJs     = trusted ? patch?.AutoStart?.Js : null,
            HideSelectors   = patch?.Hide,
            Detail          = settings?.Detail.ToString().ToLower() ?? "high",
            FpsCap          = (int)(settings?.FpsCap ?? Library.FpsCap.Cap60),
        };
    }
}
