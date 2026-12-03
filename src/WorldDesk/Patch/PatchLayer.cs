using Microsoft.Web.WebView2.Core;

namespace WorldDesk.Patch;

/// <summary>
/// Injects a small script before any page script runs
/// (AddScriptToExecuteOnDocumentCreatedAsync).
/// Each fix can be toggled. All fixes are on by default.
/// </summary>
public sealed class PatchLayer
{
    /// <summary>
    /// Register the patch script on a WebView2 instance.
    /// Call once after the CoreWebView2 is ready.
    /// </summary>
    public static Task ApplyAsync(CoreWebView2 wv, PatchOptions? opts = null)
    {
        opts ??= PatchOptions.Default;
        string script = BuildScript(opts);
        return wv.AddScriptToExecuteOnDocumentCreatedAsync(script);
    }

    static string BuildScript(PatchOptions o)
    {
        var parts = new List<string>();

        parts.Add("(function() { 'use strict';");
        parts.Add("  window.__worlddesk = { version: 1, playMode: false };");

        // ── Fake pointer lock ─────────────────────────────────────────────────
        // requestPointerLock() succeeds at once so worlds that call it on
        // "Dive in" click work immediately.
        if (o.FakePointerLock)
        {
            parts.Add("""
              (function() {
                var _lockedEl = null;
                var _origReq  = Element.prototype.requestPointerLock;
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

        // ── Fake fullscreen ───────────────────────────────────────────────────
        if (o.FakeFullscreen)
        {
            parts.Add("""
              (function() {
                var _origReq = Element.prototype.requestFullscreen;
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

        // ── Focus guard ───────────────────────────────────────────────────────
        // Prevents focus() / blur() calls stealing focus from the desktop.
        // document.hasFocus() returns true (pages use it to gate animations).
        if (o.FocusGuard)
        {
            parts.Add("""
              (function() {
                var _origFocus = HTMLElement.prototype.focus;
                HTMLElement.prototype.focus = function(opts) {};
                var _origBlur  = HTMLElement.prototype.blur;
                HTMLElement.prototype.blur = function() {};
                var _origHasFocus = document.hasFocus.bind(document);
                Object.defineProperty(document, 'hasFocus', {
                  value: function() { return true; }, configurable: true
                });
              })();
            """);
        }

        // ── Key name fix ──────────────────────────────────────────────────────
        // Backup in case a key arrives with wrong code (e.g. the Lively bug).
        // We re-derive 'code' from 'keyCode' for A–Z, 0–9, and common keys.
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
                  if (type !== 'keydown' && type !== 'keyup' && type !== 'keypress') {
                    return _origAEL.call(this, type, fn, opts);
                  }
                  _origAEL.call(this, type, function(e) {
                    if (e.code && e.code !== '' && e.code !== 'Unidentified') {
                      return fn.call(this, e);
                    }
                    var fixed = _map[e.keyCode];
                    if (fixed) {
                      Object.defineProperty(e, 'code', { value: fixed, writable: false });
                    }
                    fn.call(this, e);
                  }, opts);
                };
              })();
            """);
        }

        parts.Add("})();");
        return string.Join("\n", parts);
    }
}

public sealed class PatchOptions
{
    public bool FakePointerLock { get; init; } = true;
    public bool FakeFullscreen  { get; init; } = true;
    public bool FocusGuard      { get; init; } = true;
    public bool KeyNameFix      { get; init; } = true;

    public static readonly PatchOptions Default = new();
}
