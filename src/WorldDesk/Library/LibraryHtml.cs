using System.Text.Json;

namespace WorldDesk.Library;

/// <summary>
/// Generates the static HTML shell and the JSON world-data payload
/// that the library window's WebView2 displays.
/// </summary>
public static class LibraryHtml
{
    /// <summary>Static HTML page. Worlds are injected at runtime via PostWebMessageAsString.</summary>
    public static string Build()
    {
        var v = typeof(LibraryHtml).Assembly.GetName().Version;
        string ver = v != null ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";
        return Html.Replace("__APP_VERSION__", ver);
    }

    /// <summary>
    /// Serialise the world list for the page's 'init' message.
    /// Thumbnails are embedded as data URIs so the page works from about:blank.
    /// </summary>
    public static string BuildWorldData(
        IReadOnlyList<WorldEntry> worlds,
        string? activeId,
        Dictionary<string, CheckResult>? checks = null,
        Dictionary<string, string>? keyTemplate = null,
        float? keyTemplateSensitivity = null)
    {
        var items = worlds.Select(w =>
        {
            CheckResult? chk = null;
            checks?.TryGetValue(w.Id, out chk);
            return new
            {
                id           = w.Id,
                name         = w.Name,
                source       = w.Source.ToString(),
                needsWebGpu  = w.NeedsWebGpu,
                thumb        = ThumbDataUri(w),
                checkVerdict = chk?.Verdict,
                checkReason  = chk?.Reason,
                controls     = w.Meta?.Controls,
                extraCapture = w.Meta?.ExtraCapture,
                keyBindings  = w.Meta?.KeyBindings,
                sensitivity  = w.Meta?.Sensitivity,
                hasFolder    = w.FolderPath != null,
            };        }).ToArray();

        return JsonSerializer.Serialize(new { type = "init", worlds = items, activeId, keyTemplate, keyTemplateSensitivity });
    }

    // -- Helpers ---------------------------------------------------------------

    static string? ThumbDataUri(WorldEntry e)
    {
        if (e.ThumbPath == null || !File.Exists(e.ThumbPath)) return null;
        try
        {
            string ext  = Path.GetExtension(e.ThumbPath).ToLowerInvariant();
            string mime = ext == ".png" ? "image/png" : "image/jpeg";
            string b64  = Convert.ToBase64String(File.ReadAllBytes(e.ThumbPath));
            return $"data:{mime};base64,{b64}";
        }
        catch { return null; }
    }

    // -- HTML ------------------------------------------------------------------
    // Single-file SPA served from NavigateToString (about:blank origin).
    // Uses PostWebMessageAsString to receive world data from C#.

    static readonly string Html = """
        <!DOCTYPE html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <title>WorldDesk Library</title>
        <style>
        *,*::before,*::after{box-sizing:border-box;}
        html,body{height:100%;margin:0;}
        body{
          font-family:'Segoe UI',system-ui,sans-serif;
          background:#0d0d14;color:#e2e8f0;
          display:flex;flex-direction:column;height:100vh;overflow:hidden;
          -webkit-user-select:none;user-select:none;
        }
        /* header */
        .hdr{
          display:flex;align-items:center;gap:.7rem;
          padding:.6rem 1.1rem;background:#13131f;
          border-bottom:1px solid #1e1e30;flex-shrink:0;
        }
        .logo{font-size:.93rem;font-weight:600;color:#c7d2fe;letter-spacing:-.02em;}
        .tabs{display:flex;gap:.18rem;flex:1;}
        .tab{
          background:none;border:none;color:#64748b;
          font:inherit;font-size:.8rem;
          padding:.28rem .65rem;border-radius:5px;cursor:pointer;
          transition:color .13s,background .13s;
        }
        .tab:hover{background:#1e1e30;color:#c7d2fe;}
        .tab.active{background:#1e1e30;color:#c7d2fe;font-weight:500;}
        /* import button */
        .imp{
          background:#3730a3;color:#e0e7ff;border:none;
          font:inherit;font-size:.78rem;font-weight:500;
          padding:.28rem .82rem;border-radius:5px;cursor:pointer;
          white-space:nowrap;transition:background .13s;
        }
        .imp:hover{background:#4338ca;}
        /* import bar */
        .ibar{
          display:none;align-items:center;gap:.4rem;flex-wrap:wrap;
          padding:.5rem 1.1rem;background:#13131f;
          border-bottom:1px solid #1e1e30;flex-shrink:0;
        }
        .ibar.vis{display:flex;}
        .ibar button{
          background:#1e1e30;border:1px solid #2e2e4a;color:#a5b4fc;
          font:inherit;font-size:.76rem;padding:.25rem .6rem;border-radius:4px;cursor:pointer;
        }
        .ibar button:hover{background:#2a2a40;}
        .urow{display:none;align-items:center;gap:.4rem;flex:1;min-width:0;}
        .urow.vis{display:flex;}
        .urow input{
          flex:1;min-width:0;background:#0d0d14;border:1px solid #2e2e4a;color:#e2e8f0;
          font:inherit;font-size:.78rem;padding:.25rem .5rem;border-radius:4px;outline:none;
        }
        .urow input:focus{border-color:#6366f1;}
        /* grid */
        .grid{
          display:grid;
          grid-template-columns:repeat(auto-fill,minmax(188px,1fr));
          gap:.75rem;padding:.95rem 1.1rem;
          overflow-y:auto;flex:1;align-content:start;
        }
        /* card */
        .card{
          background:#13131f;border-radius:9px;
          border:1.5px solid transparent;cursor:pointer;
          transition:border-color .12s,transform .1s,box-shadow .12s;
          overflow:hidden;position:relative;
        }
        .card:hover{border-color:#3730a3;transform:translateY(-2px);box-shadow:0 6px 16px rgba(0,0,0,.55);}
        .card.on{border-color:#6366f1;box-shadow:0 0 0 1px #6366f1,0 6px 16px rgba(99,102,241,.22);}
        /* thumbnail */
        .th{
          width:100%;aspect-ratio:16/9;
          background:linear-gradient(135deg,#1e1e30 0%,#0d0d1a 100%);
          overflow:hidden;position:relative;
        }
        .th img{width:100%;height:100%;object-fit:cover;display:block;}
        .th-ph{
          width:100%;height:100%;
          display:flex;align-items:center;justify-content:center;
          font-size:2.2rem;opacity:.18;
        }
        /* info row */
        .info{
          padding:.48rem .68rem .52rem;
          display:flex;align-items:center;gap:.32rem;
        }
        .nm{
          flex:1;font-size:.8rem;font-weight:500;
          white-space:nowrap;overflow:hidden;text-overflow:ellipsis;color:#cbd5e1;
        }
        /* badges */
        .bdg{
          font-size:.6rem;font-weight:700;padding:.1rem .36rem;border-radius:3px;
          text-transform:uppercase;letter-spacing:.04em;white-space:nowrap;flex-shrink:0;
        }
        .webgpu{background:#78350f33;color:#fbbf24;border:1px solid #78350f66;}
        .ck-ok  {background:#14532d33;color:#4ade80;border:1px solid #14532d66;}
        .ck-warn{background:#78350f33;color:#fb923c;border:1px solid #78350f66;}
        .ck-fail{background:#7f1d1d33;color:#f87171;border:1px solid #7f1d1d66;}
        .ck-pend{background:#1e293b;  color:#64748b;border:1px solid #334155;}
        /* remove button -- overlaid on thumbnail top-right corner */
        .rm{
          display:none;position:absolute;top:.3rem;right:.3rem;
          background:rgba(0,0,0,.55);border:none;border-radius:50%;
          color:#94a3b8;width:1.4rem;height:1.4rem;
          font-size:.6rem;cursor:pointer;padding:0;line-height:1.4rem;text-align:center;
          backdrop-filter:blur(2px);
        }
        .card:hover .rm{display:block;}
        .rm:hover{background:rgba(239,68,68,.8);color:#fff;}
        /* empty state */
        .empty{
          grid-column:1/-1;text-align:center;padding:3rem 1rem;color:#2d3748;
        }
        .empty h3{font-size:.92rem;font-weight:500;margin-bottom:.3rem;color:#3d4e63;}
        .empty p{font-size:.78rem;}
        /* toast */
        #toast{
          position:fixed;top:-64px;left:50%;transform:translateX(-50%);
          background:#166534;color:#bbf7d0;
          font-size:.78rem;font-weight:600;padding:.45rem .75rem .45rem 1.1rem;
          border-radius:6px;box-shadow:0 4px 16px rgba(0,0,0,.45);
          white-space:nowrap;pointer-events:auto;
          transition:top .22s cubic-bezier(.22,1,.36,1),opacity .18s;
          opacity:0;z-index:999;
          display:flex;align-items:center;gap:.6rem;
        }
        #toast.show{top:52px;opacity:1;}
        #toast-close{
          background:none;border:none;color:#bbf7d0;
          font-size:.85rem;line-height:1;cursor:pointer;
          padding:0 2px;opacity:.7;
        }
        #toast-close:hover{opacity:1;}
        </style>
        </head>
        <body>

        <div id="toast"><span id="toast-msg"></span><button id="toast-close" onclick="dismissToast()">&#x2715;</button></div>
        <div class="hdr">
          <span class="logo">&#127758; WorldDesk</span>
          <div class="tabs">
            <button class="tab active" id="tl" onclick="showTab('l')">Library</button>
            <button class="tab"        id="tm" onclick="showTab('m')">My worlds</button>
          </div>
          <button class="imp" onclick="toggleImport()">+ Import</button>
        </div>

        <div class="ibar" id="ibar">
          <div id="ibtn">
            <button onclick="post('importFile')">&#128196; HTML file</button>
            <button onclick="post('importFolder')">&#128193; Folder</button>
            <button onclick="showUrl()">&#128279; URL</button>
          </div>
          <div class="urow" id="urow">
            <input id="urlf" type="text" placeholder="https://example.com/world.html" />
            <button onclick="addUrl()">Add</button>
            <button onclick="hideUrl()">Cancel</button>
          </div>
        </div>

        <div class="grid" id="grid"></div>

        <script>
        var worlds=[], activeId=null, tab='l', keyTemplate={}, keyTemplateSensitivity=null;

        function post(action,extra){
          window.chrome.webview.postMessage(JSON.stringify(Object.assign({action:action},extra||{})));
        }

        function showTab(t){
          tab=t;
          document.getElementById('tl').className='tab'+(t==='l'?' active':'');
          document.getElementById('tm').className='tab'+(t==='m'?' active':'');
          render();
        }

        function toggleImport(){
          var r=document.getElementById('ibar');
          r.classList.toggle('vis');
          if(!r.classList.contains('vis')) hideUrl();
        }

        function showUrl(){
          document.getElementById('ibtn').style.display='none';
          document.getElementById('urow').classList.add('vis');
          document.getElementById('urlf').focus();
        }

        function hideUrl(){
          document.getElementById('ibtn').style.display='';
          document.getElementById('urow').classList.remove('vis');
          document.getElementById('urlf').value='';
        }

        function addUrl(){
          var u=document.getElementById('urlf').value.trim();
          if(u) post('importUrl',{data:u});
          hideUrl();
          document.getElementById('ibar').classList.remove('vis');
        }

        document.getElementById('urlf').addEventListener('keydown',function(e){
          if(e.key==='Enter') addUrl();
          if(e.key==='Escape') hideUrl();
        });

        function esc(s){
          return s.replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/"/g,'&quot;');
        }

        function card(w){
          var th = w.thumb
            ? '<img src="'+esc(w.thumb)+'" alt="">'
            : '<div class="th-ph">&#127760;</div>';
          var gp = w.needsWebGpu ? '<span class="bdg webgpu">WebGPU</span>' : '';
          var ck = '';
          if(w.source!=='BuiltIn'){
            if(!w.checkVerdict)
              ck='<span class="bdg ck-pend" title="Checking...">&#8987;</span>';
            else if(w.checkVerdict==='Works')
              ck='<span class="bdg ck-ok"   title="'+esc(w.checkReason||'')+'">&#10003;</span>';
            else if(w.checkVerdict==='WorksWithWarnings')
              ck='<span class="bdg ck-warn" title="'+esc(w.checkReason||'')+'">&#9888;</span>';
            else
              ck='<span class="bdg ck-fail" title="'+esc(w.checkReason||'')+'">&#10007;</span>';
          }
          var rm = w.source!=='BuiltIn'
            ? '<button class="rm" title="Remove" onclick="rmWorld(event,\''+esc(w.id)+'\')">&#10005;</button>'
            : '';
          return '<div class="card'+(w.id===activeId?' on':'')+'" onclick="selWorld(\''+esc(w.id)+'\')">'
            + '<div class="th">'+th+rm+'</div>'
            + '<div class="info"><span class="nm">'+esc(w.name)+'</span>'+gp+ck+'</div>'
            + '</div>';
        }

        function render(){
          var f=worlds.filter(function(w){
            return tab==='l' ? w.source==='BuiltIn' : w.source!=='BuiltIn';
          });
          var g=document.getElementById('grid');
          if(f.length===0){
            g.innerHTML = tab==='l'
              ? '<div class="empty"><h3>No library worlds</h3><p>Add worlds to the Assets folder and restart.</p></div>'
              : '<div class="empty"><h3>No imported worlds yet</h3><p>Use + Import to add your own worlds.</p></div>';
          } else {
            g.innerHTML = f.map(card).join('');
          }
        }

        function selWorld(id){ activeId=id; render(); post('selectWorld',{id:id}); }
        function rmWorld(e,id){ e.stopPropagation(); post('removeWorld',{id:id}); }

        window.chrome.webview.addEventListener('message',function(ev){
          var m=JSON.parse(ev.data);
          if(m.type==='init'){ worlds=m.worlds; activeId=m.activeId; render(); }
        });
        </script>
        </body>
        </html>
        """;

    /// <summary>Unified shell with sidebar nav (Library + Settings in one window).</summary>
    public static string BuildMain()
    {
        var v = typeof(LibraryHtml).Assembly.GetName().Version;
        string ver = v != null ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";
        return MainHtml.Replace("__APP_VERSION__", ver);
    }

    static readonly string MainHtml = """
        <!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><title>WorldDesk</title>
        <style>
        *,*::before,*::after{box-sizing:border-box;}html,body{height:100%;margin:0;}
        body{font-family:'Segoe UI',system-ui,sans-serif;font-size:14px;background:#0d0d14;color:#e2e8f0;display:flex;height:100vh;overflow:hidden;-webkit-user-select:none;user-select:none;}
        nav{width:176px;flex-shrink:0;background:#0a0a10;border-right:1px solid #1a1a28;display:flex;flex-direction:column;padding:14px 0;gap:2px;}
        .logo{padding:4px 14px 16px;display:block;line-height:0;}
        .logo svg{width:148px;height:auto;display:block;}
        .nav-btn{display:flex;align-items:center;gap:10px;padding:8px 14px;cursor:pointer;color:#64748b;font-size:13px;transition:all .12s;background:none;border:none;font-family:inherit;width:100%;text-align:left;}
        .nav-btn:hover{background:#13131f;color:#c7d2fe;}
        .nav-btn.on{background:#1a1a30;color:#a5b4fc;font-weight:500;}
        .nav-btn .ic{font-size:15px;width:18px;text-align:center;}
        main{flex:1;display:flex;flex-direction:column;min-width:0;overflow:hidden;}
        .toolbar{display:flex;align-items:center;gap:8px;padding:8px 16px;background:#0d0d14;border-bottom:1px solid #1a1a28;flex-shrink:0;}
        .toolbar h2{font-size:14px;font-weight:600;color:#c7d2fe;flex:1;margin:0;}
        .btn{padding:5px 13px;border-radius:6px;border:none;font:inherit;font-size:12px;font-weight:500;cursor:pointer;transition:opacity .12s;}
        .btn:hover{opacity:.8}.btn-p{background:#4c56d9;color:#fff;}.btn-g{background:#1e1e30;color:#a0a0c8;border:1px solid #2a2a40;}.btn-p.on,.btn-g.on{outline:1.5px solid #6366f1;}
        .view{display:none;flex:1;min-height:0;}.view.on{display:flex;flex-direction:column;}
        .ibar{display:none;align-items:center;gap:6px;flex-wrap:wrap;padding:6px 16px;background:#0a0a10;border-bottom:1px solid #1a1a28;flex-shrink:0;}
        .ibar.vis{display:flex;}.ibar button,.urow button{background:#1e1e30;border:1px solid #2a2a40;color:#a5b4fc;font:inherit;font-size:12px;padding:4px 10px;border-radius:5px;cursor:pointer;}
        .ibar button:hover,.urow button:hover{background:#252540;}
        .urow{display:none;align-items:center;gap:6px;flex:1;min-width:0;}.urow.vis{display:flex;}
        .urow input{flex:1;min-width:0;background:#0d0d14;border:1px solid #2a2a40;color:#e2e8f0;font:inherit;font-size:12px;padding:4px 8px;border-radius:5px;outline:none;}
        .urow input:focus{border-color:#6366f1;}
        .grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(185px,1fr));gap:12px;padding:14px 16px;overflow-y:auto;flex:1;align-content:start;}
        .card{background:#13131f;border-radius:9px;border:1.5px solid transparent;cursor:pointer;transition:border-color .12s,transform .1s,box-shadow .12s;overflow:hidden;}
        .card:hover{border-color:#3730a3;transform:translateY(-2px);box-shadow:0 6px 16px rgba(0,0,0,.55);}
        .card.on{border-color:#6366f1;box-shadow:0 0 0 1px #6366f1,0 6px 16px rgba(99,102,241,.22);}
        .th{width:100%;aspect-ratio:16/9;background:linear-gradient(135deg,#1e1e30,#0d0d1a);overflow:hidden;position:relative;}
        .th img{width:100%;height:100%;object-fit:cover;display:block;}
        .th-ph{width:100%;height:100%;display:flex;align-items:center;justify-content:center;font-size:2rem;opacity:.18;}
        .info{padding:7px 10px 8px;display:flex;align-items:center;gap:5px;}
        .nm{flex:1;font-size:12px;font-weight:500;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;color:#cbd5e1;}
        .bdg{font-size:10px;font-weight:700;padding:2px 5px;border-radius:3px;text-transform:uppercase;letter-spacing:.04em;flex-shrink:0;}
        .webgpu{background:#78350f33;color:#fbbf24;border:1px solid #78350f55;}
        .ck-ok{background:#14532d33;color:#4ade80;border:1px solid #14532d55;}
        .ck-warn{background:#78350f33;color:#fb923c;border:1px solid #78350f55;}
        .ck-fail{background:#7f1d1d33;color:#f87171;border:1px solid #7f1d1d55;}
        .ck-pend{background:#1e293b;color:#64748b;border:1px solid #334155;}
        .rm{display:none;position:absolute;top:.3rem;right:.3rem;background:rgba(0,0,0,.55);border:none;border-radius:50%;color:#94a3b8;width:1.4rem;height:1.4rem;font-size:.6rem;cursor:pointer;padding:0;line-height:1.4rem;text-align:center;backdrop-filter:blur(2px);}
        .card:hover .rm{display:block;}.rm:hover{background:rgba(239,68,68,.8);color:#fff;}
        .kbtn{display:none;background:none;border:none;color:#475569;font-size:12px;cursor:pointer;padding:1px 3px;line-height:1;flex-shrink:0;}
        .card:hover .kbtn{display:block;}.kbtn:hover{color:#a5b4fc;}
        .mbg{display:none;position:fixed;inset:0;background:rgba(0,0,0,.72);z-index:200;align-items:center;justify-content:center;}
        .mbg.vis{display:flex;}
        .modal{background:#13131f;border:1px solid #2a2a40;border-radius:12px;width:460px;max-width:90vw;overflow:hidden;display:flex;flex-direction:column;}
        .modal-head{background:#0a0a18;padding:12px 18px;border-bottom:1px solid #2a2a40;display:flex;align-items:center;gap:8px;}
        .modal-head .dot{width:7px;height:7px;border-radius:50%;background:#6366f1;}
        .modal-head h4{font-size:11px;font-weight:600;letter-spacing:.08em;text-transform:uppercase;color:#6e6e96;margin:0;}
        .modal-head .wname{font-size:13px;font-weight:700;color:#e2e8f0;margin-left:auto;}
        .col-hd{display:grid;grid-template-columns:1fr 130px;padding:6px 18px;font-size:10px;letter-spacing:.1em;text-transform:uppercase;color:#2a2a55;border-bottom:1px solid #1a1a28;}
        .kb-row{display:grid;grid-template-columns:1fr 130px;padding:7px 18px;align-items:center;border-bottom:1px solid #15151f;transition:background .12s;}
        .kb-row:hover{background:#15151f;}
        .kb-row:last-child{border-bottom:none;}
        .kb-action{font-size:13px;color:#cbd5e1;}
        .kb-btn{background:#1a1a2e;border:1px solid #2a2a45;border-radius:5px;color:#c084fc;font-size:11px;font-weight:700;letter-spacing:.04em;padding:5px 0;width:120px;cursor:pointer;text-align:center;font-family:monospace;transition:border-color .12s,background .12s;}
        .kb-btn:hover{border-color:#6366f1;background:#1e1e38;}
        .kb-btn.capturing{border-color:#a855f7;background:#1a0a2e;color:#f0abfc;animation:kbp 1s infinite;}
        .kb-btn.modified{border-color:#3b82f6;color:#93c5fd;}
        .kb-btn.tpl{border-color:#10b981;color:#6ee7b7;}
        @keyframes kbp{0%,100%{border-color:#a855f7;}50%{border-color:#7c3aed;}}
        .modal-foot{padding:10px 18px;display:flex;justify-content:space-between;align-items:center;border-top:1px solid #2a2a40;}
        .btn-reset-all{background:none;border:1px solid #2a2a40;color:#475569;font:inherit;font-size:11px;padding:5px 10px;border-radius:5px;cursor:pointer;}.btn-reset-all:hover{border-color:#ef4444;color:#ef4444;}
        .empty{grid-column:1/-1;text-align:center;padding:3rem 1rem;color:#2d3748;}
        .empty h3{font-size:13px;font-weight:500;margin-bottom:4px;color:#3d4e63;}.empty p{font-size:12px;}
        .sbody{flex:1;overflow-y:auto;padding:20px 24px;}
        section{margin-bottom:22px;}
        h3{font-size:11px;font-weight:600;text-transform:uppercase;letter-spacing:.8px;color:#6e6e96;margin-bottom:10px;}
        .row{display:flex;align-items:center;padding:5px 0;}
        label{cursor:pointer;display:flex;align-items:center;gap:8px;color:#c8c8e8;font-size:13px;}
        input[type=checkbox],input[type=radio]{accent-color:#6c7bff;width:14px;height:14px;cursor:pointer;}
        .chips{display:flex;gap:6px;flex-wrap:wrap;}
        .chip{padding:5px 14px;border-radius:20px;border:1px solid #2a2a40;background:#151522;color:#a0a0c8;cursor:pointer;font-size:12px;transition:all .15s;}
        .chip.on{background:#2a2d6e;border-color:#6c7bff;color:#fff;}
        .chip:hover:not(.on){border-color:#3a3a58;color:#c8c8e8;}
        .note{font-size:11px;color:#555570;margin-top:6px;}
        .sfooter{padding:12px 24px;border-top:1px solid #1a1a28;display:flex;justify-content:flex-end;flex-shrink:0;}
        .htbl{width:100%;border-collapse:collapse;font-size:13px;}
        .htbl tr{border-bottom:1px solid #15151f;}
        .htbl td{padding:7px 4px;color:#cbd5e1;vertical-align:top;}
        .htbl td.key{font-family:monospace;font-size:12px;color:#a5b4fc;white-space:nowrap;width:140px;padding-right:12px;}
        .upd-nav{display:none;margin-top:auto;width:100%;}
        .upd-nav.vis{display:block;}
        .upd-nav-btn{display:flex;align-items:center;gap:.5rem;width:100%;background:#2a0a4a;border:1px solid #7c3aed;color:#d8b4fe;font:inherit;font-size:.78rem;font-weight:700;padding:.45rem .7rem;border-radius:6px;cursor:pointer;transition:background .12s;text-align:left;}
        .upd-nav-btn:hover{background:#3b1060;}
        .upd-nav-ic{font-size:.85rem;}
        /* update modal */
        #upd-overlay{display:none;position:fixed;inset:0;z-index:1000;background:rgba(0,0,0,.55);backdrop-filter:blur(2px);align-items:center;justify-content:center;}
        #upd-overlay.vis{display:flex;}
        #upd-card{background:#160b24;border:1px solid #7c3aed;border-radius:10px;width:320px;max-width:90%;padding:20px;box-shadow:0 8px 32px rgba(0,0,0,.65);animation:updIn .18s ease;}
        @keyframes updIn{from{transform:translateY(14px);opacity:0;}to{transform:none;opacity:1;}}
        #upd-card-head{display:flex;align-items:center;margin-bottom:12px;}
        #upd-card-label{font-size:.82rem;font-weight:700;letter-spacing:.06em;text-transform:uppercase;color:#a855f7;flex:1;}
        #upd-card-close{background:none;border:none;color:#6b6b8a;font-size:.95rem;cursor:pointer;padding:0 2px;line-height:1;}
        #upd-card-close:hover{color:#e2e8f0;}
        #updVer{font-size:1rem;font-weight:600;color:#e2e8f0;margin-bottom:8px;}
        #updNotes{font-size:.78rem;color:#8878aa;line-height:1.55;max-height:90px;overflow-y:auto;white-space:pre-wrap;word-break:break-word;margin-bottom:14px;}
        .upd-actions{display:flex;gap:8px;}
        .upd-btn-install{flex:1;background:#3b0764;border:1px solid #7c3aed;color:#e9d5ff;font:inherit;font-size:.8rem;font-weight:600;padding:.5rem 0;border-radius:6px;cursor:pointer;transition:background .12s;}
        .upd-btn-install:hover{background:#4c0a85;}.upd-btn-install:disabled{opacity:.5;cursor:default;}
        .upd-btn-later{background:none;border:1px solid #2a2a40;color:#64748b;font:inherit;font-size:.8rem;padding:.5rem .9rem;border-radius:6px;cursor:pointer;transition:border-color .12s;}
        .upd-btn-later:hover{border-color:#4a4a60;color:#94a3b8;}
        #updStatus{font-size:.72rem;color:#7c7cac;margin-top:8px;text-align:center;min-height:14px;}
        /* toast */
        #toast{position:fixed;top:-64px;left:50%;transform:translateX(-50%);background:#166534;color:#bbf7d0;font-size:.78rem;font-weight:600;padding:.45rem .75rem .45rem 1.1rem;border-radius:6px;box-shadow:0 4px 16px rgba(0,0,0,.45);white-space:nowrap;pointer-events:auto;transition:top .22s cubic-bezier(.22,1,.36,1),opacity .18s;opacity:0;z-index:1100;display:flex;align-items:center;gap:.6rem;}
        #toast.show{top:14px;opacity:1;}
        #toast-close{background:none;border:none;color:#bbf7d0;font-size:.85rem;line-height:1;cursor:pointer;padding:0 2px;opacity:.7;}
        #toast-close:hover{opacity:1;}
        </style></head><body>
        <div id="toast"><span id="toast-msg"></span><button id="toast-close" onclick="dismissToast()">&#x2715;</button></div>
        <nav>
          <div class="logo"><svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 220 48"><defs><radialGradient id="hsg" cx="38%" cy="32%" r="65%"><stop offset="0%" stop-color="#818cf8"/><stop offset="45%" stop-color="#4f46e5"/><stop offset="100%" stop-color="#1e1b4b"/></radialGradient><clipPath id="hsc"><circle cx="24" cy="24" r="18"/></clipPath></defs><circle cx="24" cy="24" r="18" fill="url(#hsg)"/><ellipse cx="24" cy="24" rx="18" ry="5.5" fill="none" stroke="#a5b4fc" stroke-width=".7" opacity=".40" clip-path="url(#hsc)"/><ellipse cx="24" cy="24" rx="18" ry="11" fill="none" stroke="#a5b4fc" stroke-width=".7" opacity=".24" clip-path="url(#hsc)"/><line x1="24" y1="6" x2="24" y2="42" stroke="#a5b4fc" stroke-width=".7" opacity=".33" clip-path="url(#hsc)"/><line x1="6" y1="24" x2="42" y2="24" stroke="#a5b4fc" stroke-width=".7" opacity=".33" clip-path="url(#hsc)"/><ellipse cx="19" cy="18" rx="6" ry="4" fill="white" opacity=".12"/><text x="52" y="20" font-family="'Segoe UI',system-ui,sans-serif" font-size="17" font-weight="800" letter-spacing="-.01em" fill="#e2e8f0">World</text><text x="52" y="39" font-family="'Segoe UI',system-ui,sans-serif" font-size="17" font-weight="800" letter-spacing="-.01em" fill="#818cf8">Desk</text></svg></div>
          <button class="nav-btn on" id="nl" onclick="showView('library')"><span class="ic">&#127760;</span>Library</button>
          <button class="nav-btn" id="ns" onclick="showView('settings')"><span class="ic">&#9881;&#65039;</span>Settings</button>
          <button class="nav-btn" id="na" onclick="showView('about')"><span class="ic">&#10067;</span>Help</button>
          <div class="upd-nav" id="updNav">
            <button class="upd-nav-btn" onclick="openUpdModal()"><span class="upd-nav-ic">&#11088;</span>Update ready</button>
          </div>
        </nav>
        <main>
          <div class="view on" id="v-library">
            <div class="toolbar">
              <h2>Library</h2>
              <button class="btn btn-p on" id="tbB" onclick="libTab('builtin')">Built-in</button>
              <button class="btn btn-g" id="tbM" onclick="libTab('mine')">My worlds</button>
              <button class="btn btn-p" onclick="toggleImport()">+ Import</button>
            </div>
            <div class="ibar" id="ibar">
              <div id="ibtn">
                <span style="font-size:11px;color:#555570;margin-right:4px;">Import any HTML scene:</span>
                <button onclick="post('importFile')">&#128196; HTML file</button>
                <button onclick="post('importFolder')">&#128193; Folder</button>
                <button onclick="showUrl()">&#128279; URL</button>
              </div>
              <div class="urow" id="urow">
                <input id="urlf" type="text" placeholder="https://example.com/world.html"/>
                <button onclick="addUrl()">Add</button><button onclick="hideUrl()">Cancel</button>
              </div>
            </div>
            <div class="grid" id="grid"></div>
          </div>
          <div class="view" id="v-settings">
            <div class="toolbar"><h2>Settings</h2></div>
            <div class="sbody">
              <section>
                <h3>Auto-pause</h3>
                <div class="row"><label><input type="checkbox" id="chkFs">Full-screen app</label></div>
                <div class="row"><label><input type="checkbox" id="chkLock">Screen locked or display off</label></div>
              </section>
              <section>
                <h3>Detail</h3>
                <div class="chips">
                  <div class="chip" data-g="detail" data-v="low">Low</div>
                  <div class="chip" data-g="detail" data-v="medium">Medium</div>
                  <div class="chip on" data-g="detail" data-v="high">High</div>
                </div>
              </section>
              <section>
                <h3>FPS cap</h3>
                <div class="chips">
                  <div class="chip" data-g="fps" data-v="30">30</div>
                  <div class="chip on" data-g="fps" data-v="60">60</div>
                  <div class="chip" data-g="fps" data-v="0">Uncapped</div>
                </div>
              </section>
              <section>
                <h3>System</h3>
                <div class="row"><label><input type="checkbox" id="chkMute">Mute world sound</label></div>
                <div class="row"><label><input type="checkbox" id="chkStartup">Start with Windows</label></div>
                <div class="row"><label><input type="checkbox" id="chkHideTaskbar">Hide taskbar in play mode</label></div>
              </section>
            </div>
            <div class="sfooter">
              <button class="btn btn-p" onclick="saveSettings()">Save</button>
            </div>
          </div>
          <div class="view" id="v-about">
            <div class="toolbar"><h2>Help &amp; About</h2></div>
            <div class="sbody" style="overflow-y:auto;">
              <section>
                <h3>&#128194; Importing worlds</h3>
                <div class="note" style="margin-bottom:8px;">A world is any HTML file that listens for <code style="background:#1a1a30;padding:1px 5px;border-radius:3px;font-size:11px;">keydown</code> / <code style="background:#1a1a30;padding:1px 5px;border-radius:3px;font-size:11px;">mousemove</code> events and renders a scene — a Three.js demo, a Babylon.js scene, a Shadertoy export, or anything that runs in a browser.</div>
                <table class="htbl">
                  <tr><td class="key">&#128196; HTML file</td><td>Import a single <code style="font-size:11px">.html</code> file. Best for self-contained scenes with no external assets.</td></tr>
                  <tr><td class="key">&#128193; Folder</td><td>Import a folder containing <code style="font-size:11px">index.html</code> plus assets (textures, JS, GLSL). Use this for most real scenes.</td></tr>
                  <tr><td class="key">&#128279; URL</td><td>Point to any public HTML URL. The page loads live — no files copied.</td></tr>
                </table>
                <div class="note" style="margin-top:8px;">&#128161; Study the built-in <strong>Abyssal Garden</strong> world as a reference — open its folder in Library → ⌨ to see how it declares actions and key mappings.</div>
              </section>
              <section>
                <h3>&#127918; Play mode</h3>
                <table class="htbl">
                  <tr><td class="key">Ctrl+Alt+P</td><td>Enter / exit play mode</td></tr>
                  <tr><td class="key">Esc</td><td>Exit play mode</td></tr>
                </table>
              </section>
              <section>
                <h3>&#127918; Controls in play mode</h3>
                <table class="htbl">
                  <tr><td class="key">W A S D</td><td>Move forward / left / back / right <span style="color:#555570">(default)</span></td></tr>
                  <tr><td class="key">E / Q</td><td>Move up / down <span style="color:#555570">(default)</span></td></tr>
                  <tr><td class="key">Shift</td><td>Move fast <span style="color:#555570">(default)</span></td></tr>
                  <tr><td class="key">Mouse</td><td>Look around</td></tr>
                  <tr><td class="key">1 – 5</td><td>Switch scene (world-defined)</td></tr>
                </table>
                <div class="note">These are the default keys. Each world can define its own — configure them with the &#9000; button on the world card.</div>
              </section>
              <section>
                <h3>&#9000; Key bindings</h3>
                <table class="htbl">
                  <tr><td class="key">Click key</td><td>Enter capture mode</td></tr>
                  <tr><td class="key">Press a key</td><td>Assign it to that action</td></tr>
                  <tr><td class="key">Esc</td><td>Cancel capture</td></tr>
                  <tr><td class="key">Reset All</td><td>Restore world defaults</td></tr>
                  <tr><td class="key">Set as default</td><td>Save as template for new worlds</td></tr>
                  <tr><td class="key">Load default</td><td>Fill from your saved template</td></tr>
                </table>
              </section>
              <section>
                <h3>&#9881; Settings</h3>
                <table class="htbl">
                  <tr><td class="key">Detail</td><td>Rendering quality (Low / Medium / High / Ultra)</td></tr>
                  <tr><td class="key">FPS cap</td><td>Max frames per second</td></tr>
                  <tr><td class="key">Mute world sound</td><td>Silence all audio from the wallpaper</td></tr>
                  <tr><td class="key">Full-screen app</td><td>Pause wallpaper when a full-screen app runs</td></tr>
                  <tr><td class="key">Screen locked</td><td>Pause wallpaper when the screen is locked</td></tr>
                  <tr><td class="key">Start with Windows</td><td>Launch WorldDesk at login</td></tr>
                  <tr><td class="key">Hide taskbar</td><td>Hide the taskbar when play mode is active</td></tr>
                </table>
              </section>
              <section>
                <h3><svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 16 16" width="14" height="14" style="vertical-align:-2px;margin-right:4px"><defs><radialGradient id="hdig" cx="38%" cy="32%" r="65%"><stop offset="0%" stop-color="#818cf8"/><stop offset="45%" stop-color="#4f46e5"/><stop offset="100%" stop-color="#1e1b4b"/></radialGradient></defs><circle cx="8" cy="8" r="7" fill="url(#hdig)"/><ellipse cx="8" cy="8" rx="7" ry="2.2" fill="none" stroke="#a5b4fc" stroke-width=".5" opacity=".4"/><line x1="8" y1="1" x2="8" y2="15" stroke="#a5b4fc" stroke-width=".5" opacity=".33"/></svg>About</h3>
                <div style="display:flex;align-items:center;gap:14px;padding:6px 0 10px;">
                  <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 48 48" width="40" height="40" style="flex-shrink:0"><defs><radialGradient id="absg" cx="38%" cy="32%" r="65%"><stop offset="0%" stop-color="#818cf8"/><stop offset="45%" stop-color="#4f46e5"/><stop offset="100%" stop-color="#1e1b4b"/></radialGradient><clipPath id="absc"><circle cx="24" cy="24" r="20"/></clipPath></defs><circle cx="24" cy="24" r="20" fill="url(#absg)"/><ellipse cx="24" cy="24" rx="20" ry="6" fill="none" stroke="#a5b4fc" stroke-width=".8" opacity=".4" clip-path="url(#absc)"/><ellipse cx="24" cy="24" rx="20" ry="12" fill="none" stroke="#a5b4fc" stroke-width=".8" opacity=".24" clip-path="url(#absc)"/><line x1="24" y1="4" x2="24" y2="44" stroke="#a5b4fc" stroke-width=".8" opacity=".33" clip-path="url(#absc)"/><line x1="4" y1="24" x2="44" y2="24" stroke="#a5b4fc" stroke-width=".8" opacity=".33" clip-path="url(#absc)"/><ellipse cx="19" cy="18" rx="6" ry="4" fill="white" opacity=".12"/></svg>
                  <div>
                    <div style="font-size:16px;font-weight:700;color:#e2e8f0;">WorldDesk</div>
                    <div style="font-size:12px;color:#64748b;margin-top:2px;">Version __APP_VERSION__</div>
                  </div>
                </div>
                <div class="note">Live 3D wallpapers behind your desktop icons. Import any WebGL world or use the built-in library.</div>
                <div class="note" style="margin-top:10px;border-top:1px solid #1a1a28;padding-top:10px;">
                  <strong style="color:#a5b4fc;">Credits</strong><br>
                  <span style="color:#64748b;">Abyssal Garden &copy; 2026 Maksymilian Dendura &mdash; MIT License</span>
                </div>
              </section>
            </div>
          </div>
        </main>
        <script>
        var worlds=[],activeId=null,libFilter='builtin';
        function post(a,x){window.chrome.webview.postMessage(JSON.stringify(Object.assign({action:a},x||{})));}
        function showView(v){
          ['library','settings','about'].forEach(function(n){
            document.getElementById('v-'+n).classList.toggle('on',n===v);
            document.getElementById('n'+n[0]).classList.toggle('on',n===v);
          });
        }
        function libTab(f){
          libFilter=f;
          document.getElementById('tbB').className='btn '+(f==='builtin'?'btn-p on':'btn-g');
          document.getElementById('tbM').className='btn '+(f==='mine'?'btn-p on':'btn-g');
          render();
        }
        function toggleImport(){var b=document.getElementById('ibar');b.classList.toggle('vis');if(!b.classList.contains('vis'))hideUrl();}
        function showUrl(){document.getElementById('ibtn').style.display='none';document.getElementById('urow').classList.add('vis');document.getElementById('urlf').focus();}
        function hideUrl(){document.getElementById('ibtn').style.display='';document.getElementById('urow').classList.remove('vis');document.getElementById('urlf').value='';}
        function addUrl(){var u=document.getElementById('urlf').value.trim();if(u)post('importUrl',{data:u});hideUrl();document.getElementById('ibar').classList.remove('vis');}
        document.getElementById('urlf').addEventListener('keydown',function(e){if(e.key==='Enter')addUrl();if(e.key==='Escape')hideUrl();});
        function esc(s){return String(s).replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/"/g,'&quot;');}
        function cardHtml(w){
          var th=w.thumb?'<img src="'+esc(w.thumb)+'" alt="">':'<div class="th-ph">&#127760;</div>';
          var gp=w.needsWebGpu?'<span class="bdg webgpu">WebGPU</span>':'',ck='';
          if(w.source!=='BuiltIn'){
            if(!w.checkVerdict)ck='<span class="bdg ck-pend" title="Checking...">&#8987;</span>';
            else if(w.checkVerdict==='Works')ck='<span class="bdg ck-ok" title="'+esc(w.checkReason||'')+'">&#10003;</span>';
            else if(w.checkVerdict==='WorksWithWarnings')ck='<span class="bdg ck-warn" title="'+esc(w.checkReason||'')+'">&#9888;</span>';
            else ck='<span class="bdg ck-fail" title="'+esc(w.checkReason||'')+'">&#10007;</span>';
          }
          var rm=w.source!=='BuiltIn'?'<button class="rm" title="Remove" onclick="rmWorld(event,\''+esc(w.id)+'\')">&#10005;</button>':'';
          var kb=w.hasFolder?'<button class="kbtn" title="Configure keys" onclick="openKeys(event,\''+esc(w.id)+'\')">&#9000;</button>':'';
          return '<div class="card'+(w.id===activeId?' on':'')+'" onclick="selWorld(\''+esc(w.id)+'\')">'
            +'<div class="th">'+th+rm+'</div><div class="info"><span class="nm">'+esc(w.name)+'</span>'+gp+ck+kb+'</div></div>';
        }
        function render(){
          var f=worlds.filter(function(w){return libFilter==='builtin'?w.source==='BuiltIn':w.source!=='BuiltIn';});
          document.getElementById('grid').innerHTML=f.length===0
            ?'<div class="empty"><h3>'+(libFilter==='builtin'?'No built-in worlds':'No imported worlds yet')+'</h3>'
              +'<p>'+(libFilter==='builtin'?'Add worlds to Assets and restart.':'Use + Import to add your own.')+'</p></div>'
            :f.map(cardHtml).join('');
        }
        function selWorld(id){activeId=id;render();post('selectWorld',{id:id});}
        function rmWorld(e,id){e.stopPropagation();post('removeWorld',{id:id});}
        document.querySelectorAll('.chip').forEach(function(c){
          c.addEventListener('click',function(){
            document.querySelectorAll('.chip[data-g="'+c.dataset.g+'"]').forEach(function(x){x.classList.remove('on');});
            c.classList.add('on');
          });
        });
        function saveSettings(){
          post('saveSettings',{s:{
            autoPauseFullScreen:document.getElementById('chkFs').checked,
            autoPauseLocked:document.getElementById('chkLock').checked,
            detail:document.querySelector('.chip[data-g="detail"].on')?.dataset.v||'high',
            fpsCap:document.querySelector('.chip[data-g="fps"].on')?.dataset.v||'60',
            startWithWindows:document.getElementById('chkStartup').checked,
            mute:document.getElementById('chkMute').checked,
            hideTaskbarInPlayMode:document.getElementById('chkHideTaskbar').checked,
          }});
          showToast('Settings saved');
        }
        var _toastTimer=null;
        function showToast(msg){
          var t=document.getElementById('toast');
          document.getElementById('toast-msg').textContent=msg+' \u2713';
          if(_toastTimer)clearTimeout(_toastTimer);
          t.classList.add('show');
          _toastTimer=setTimeout(function(){t.classList.remove('show');_toastTimer=null;},2200);
        }
        function dismissToast(){
          var t=document.getElementById('toast');
          t.classList.remove('show');
          if(_toastTimer){clearTimeout(_toastTimer);_toastTimer=null;}
        }
        window.chrome.webview.addEventListener('message',function(ev){
          var m=JSON.parse(ev.data);
          if(m.type==='init'){worlds=m.worlds;activeId=m.activeId;keyTemplate=m.keyTemplate||{};keyTemplateSensitivity=m.keyTemplateSensitivity||null;render();}
          else if(m.type==='showView'){showView(m.view);}
          else if(m.type==='switchTab'){libTab(m.tab);}
          else if(m.type==='updateAvailable'){
            document.getElementById('updVer').textContent=m.version;
            var notes=document.getElementById('updNotes');
            if(m.notes){notes.textContent=m.notes;notes.style.display='';}
            else{notes.style.display='none';}
            openUpdModal();
          }
          else if(m.type==='updateStatus'){
            document.getElementById('updStatus').textContent=m.status;
            document.getElementById('updBtn').disabled=true;
          }
          else if(m.type==='settings'){
            document.getElementById('chkFs').checked=m.autoPauseFullScreen;
            document.getElementById('chkLock').checked=m.autoPauseLocked;
            document.getElementById('chkStartup').checked=m.startWithWindows;
            document.getElementById('chkMute').checked=m.mute;
            document.getElementById('chkHideTaskbar').checked=m.hideTaskbarInPlayMode;
            ['detail','fps'].forEach(function(g){
              var val=g==='detail'?m.detail:m.fpsCap;
              document.querySelectorAll('.chip[data-g="'+g+'"]').forEach(function(c){c.classList.toggle('on',c.dataset.v===String(val));});
            });
          }
        });
        function installUpdate(){
          document.getElementById('updBtn').disabled=true;
          document.getElementById('updStatus').textContent='Starting download\u2026';
          post('installUpdate');
        }
        </script>
        <!-- Key bindings modal -->
        <div class="mbg" id="mbg" onclick="if(event.target===this)closeKeys()">
          <div class="modal">
            <div class="modal-head">
              <div class="dot"></div>
              <h4>Key Bindings</h4>
              <span class="wname" id="mTitle"></span>
            </div>
            <div class="col-hd"><span>Action</span><span>Key</span></div>
            <div id="krows" style="max-height:260px;overflow-y:auto;"></div>
            <div style="padding:8px 18px 0;border-top:1px solid #1a1a28;">
              <div style="display:flex;align-items:center;gap:10px;padding:6px 0;">
                <span style="font-size:12px;color:#94a3b8;flex:1;">Mouse sensitivity</span>
                <input id="inpSens" type="number" min="1" max="10" step="1" value="3"
                       title="1 = slowest  &bull;  3 = default  &bull;  10 = fastest"
                       onblur="var v=Math.round(parseFloat(this.value)||3);v=Math.max(1,Math.min(10,v));this.value=v;"
                       style="width:60px;background:#1a1a2e;border:1px solid #2a2a45;border-radius:5px;
                              color:#a5b4fc;font-size:12px;font-family:monospace;padding:4px 8px;text-align:right;">
                <span style="font-size:10px;color:#3a3a55;">1&ndash;10 &nbsp;(default 3)</span>
              </div>
            </div>
            <div class="modal-foot">
              <button class="btn-reset-all" onclick="resetAllKeys()">Reset All</button>
              <div style="display:flex;gap:8px;">
                <button class="btn btn-g" onclick="saveAsTemplate()" title="Apply these keys to all new worlds">Set as default</button>
                <button class="btn btn-g" onclick="loadTemplate()" title="Fill with saved default keys">Load default</button>
                <button class="btn btn-g" onclick="closeKeys()">Cancel</button>
                <button class="btn btn-p" id="btnSaveKeys" onclick="saveKeys()">Save</button>
              </div>
            </div>
          </div>
        </div>
        <script>
        var keysWorldId=null;
        var _kbDefaults={};  // action -> defaultCode
        var _cap=null;
        function actionLabel(id){
          return id.replace(/[._-]/g,' ').replace(/\b\w/g,function(c){return c.toUpperCase();});
        }
        function codeLabel(code){
          if(!code)return '�';
          if(code.startsWith('Key'))return code[3].toUpperCase();
          if(code.startsWith('Digit'))return code[5];
          if(code==='Space')return 'Space';
          if(code==='ShiftLeft'||code==='ShiftRight')return 'Shift';
          if(code==='ControlLeft'||code==='ControlRight')return 'Ctrl';
          if(code==='AltLeft'||code==='AltRight')return 'Alt';
          if(code==='ArrowLeft')return '\u2190';
          if(code==='ArrowRight')return '\u2192';
          if(code==='ArrowUp')return '\u2191';
          if(code==='ArrowDown')return '\u2193';
          return code;
        }
        function keyEventToCode(ev){
          if(ev.code)return ev.code;
          if(ev.key===' ')return 'Space';
          if(ev.key.length===1)return 'Key'+ev.key.toUpperCase();
          return ev.key;
        }
        function openKeys(e,id){
          e.stopPropagation();
          keysWorldId=id;
          var w=worlds.find(function(x){return x.id===id;});
          if(!w)return;
          document.getElementById('mTitle').textContent=w.name;
          _kbDefaults={};
          var ctr=document.getElementById('krows');
          ctr.innerHTML='';
          if(!w.controls||!Object.keys(w.controls).length){
            ctr.innerHTML='<div style="padding:20px 18px;color:#555570;font-size:12px;">This world has no configurable keys.</div>';
          } else {
            Object.entries(w.controls).forEach(function(kv){
              var action=kv[0],defaultCode=kv[1];
              _kbDefaults[action]=defaultCode;
              var currentCode=(w.keyBindings&&w.keyBindings[action])||defaultCode;
              var isModified=currentCode!==defaultCode;
              addKbRow(action,defaultCode,currentCode,isModified);
            });
          }
          document.getElementById('mbg').classList.add('vis');
          // Populate sensitivity field: convert raw to display (�1000), default 5
          var sv=w.sensitivity!=null?Math.round(w.sensitivity/0.002):3;
          document.getElementById('inpSens').value=Math.max(1,Math.min(10,sv));
        }
        function addKbRow(action,defaultCode,currentCode,isModified){
          var row=document.createElement('div');row.className='kb-row';
          row.dataset.action=action;
          var label=document.createElement('span');label.className='kb-action';label.textContent=actionLabel(action);
          var fromTpl=isModified&&keyTemplate[action]&&keyTemplate[action]===currentCode;
          var btn=document.createElement('button');
          btn.className='kb-btn'+(isModified?(fromTpl?' tpl':' modified'):'');
          btn.textContent=codeLabel(currentCode);
          if(fromTpl)btn.title='From default template';
          btn.dataset.code=currentCode;
          btn.dataset.default=defaultCode;
          btn.addEventListener('click',function(ev){ev.stopPropagation();_startCap(btn);});
          row.appendChild(label);row.appendChild(btn);
          document.getElementById('krows').appendChild(row);
        }
        function _startCap(btn){
          if(_cap){_cap.classList.remove('capturing');_cap.textContent=codeLabel(_cap.dataset.code);}
          _cap=btn;
          btn.dataset.prev=btn.dataset.code;
          btn.textContent='? PRESS KEY';
          btn.classList.add('capturing');
        }
        function _cancelCap(){
          if(!_cap)return;
          _cap.textContent=codeLabel(_cap.dataset.code);
          _cap.classList.remove('capturing');_cap=null;
        }
        document.addEventListener('keydown',function(ev){
          if(!_cap)return;
          ev.preventDefault();ev.stopPropagation();
          var k=ev.key;
          if(['Shift','Control','Alt','Meta'].includes(k))return;
          if(k==='Escape'){_cancelCap();return;}
          var code=keyEventToCode(ev);
          _cap.dataset.code=code;
          _cap.textContent=codeLabel(code);
          var isModified=code!==_cap.dataset.default;
          var fromTpl=isModified&&keysWorldId&&keyTemplate[_cap.closest('.kb-row')?.dataset.action]===code;
          _cap.classList.toggle('modified',isModified&&!fromTpl);
          _cap.classList.toggle('tpl',!!fromTpl);
          _cap.classList.remove('capturing');_cap=null;
        },true);
        document.addEventListener('mousedown',function(ev){
          if(_cap&&ev.target!==_cap)_cancelCap();
        },true);
        function resetAllKeys(){
          document.getElementById('krows').querySelectorAll('.kb-btn').forEach(function(btn){
            var def=btn.dataset.default;
            btn.dataset.code=def;btn.textContent=codeLabel(def);btn.classList.remove('modified','capturing');
          });
          if(_cap)_cap=null;
        }
        function saveAsTemplate(){
          var bindings={};
          document.getElementById('krows').querySelectorAll('.kb-row').forEach(function(row){
            var action=row.dataset.action;
            var btn=row.querySelector('.kb-btn');
            if(btn&&btn.dataset.code)bindings[action]=btn.dataset.code;
          });
          var sens=Math.max(1,Math.min(10,Math.round(parseFloat(document.getElementById('inpSens').value)||3)))*0.002;
          post('saveTemplate',{keyBindings:bindings,sensitivity:sens});
          keyTemplate=bindings;keyTemplateSensitivity=sens;
          // Refresh tpl class on buttons
          document.getElementById('krows').querySelectorAll('.kb-row').forEach(function(row){
            var action=row.dataset.action,btn=row.querySelector('.kb-btn');
            if(!btn)return;
            var isMod=btn.dataset.code!==btn.dataset.default;
            var fromTpl=isMod&&keyTemplate[action]&&keyTemplate[action]===btn.dataset.code;
            btn.classList.toggle('modified',isMod&&!fromTpl);btn.classList.toggle('tpl',!!fromTpl);
          });
          var b=document.getElementById('btnSaveKeys');
          var prev=b.textContent;b.textContent='Default saved';b.style.background='#166534';
          setTimeout(function(){b.textContent=prev;b.style.background='';},1500);
          showToast('Default keys saved');
        }
        function loadTemplate(){
          if(!Object.keys(keyTemplate).length)return;
          document.getElementById('krows').querySelectorAll('.kb-row').forEach(function(row){
            var action=row.dataset.action;
            var btn=row.querySelector('.kb-btn');
            if(!btn||!keyTemplate[action])return;
            var code=keyTemplate[action];
            btn.dataset.code=code;
            btn.textContent=codeLabel(code);
            var isMod=code!==btn.dataset.default;
            btn.classList.toggle('modified',isMod&&keyTemplate[action]!==code);
            btn.classList.toggle('tpl',isMod);  // green = from template
          });
          // Also restore template sensitivity if one was saved
          if(keyTemplateSensitivity!=null){
            var sv2=Math.max(1,Math.min(10,Math.round(keyTemplateSensitivity/0.002)));
            document.getElementById('inpSens').value=sv2;
          }
        }
        function saveKeys(){
          var bindings={};
          document.getElementById('krows').querySelectorAll('.kb-row').forEach(function(row){
            var action=row.dataset.action;
            var btn=row.querySelector('.kb-btn');
            var code=btn?btn.dataset.code:'';
            var def=btn?btn.dataset.default:'';
            if(code&&code!==def)bindings[action]=code;
          });
          var sens=(Math.max(1,Math.min(10,Math.round(parseFloat(document.getElementById('inpSens').value)||3)))*0.002);
          document.getElementById('inpSens').value=Math.round(sens/0.002);
          post('saveBindings',{id:keysWorldId,keyBindings:bindings,sensitivity:sens});
          var w=worlds.find(function(x){return x.id===keysWorldId;});
          if(w){w.keyBindings=bindings;w.sensitivity=sens;}
          // Update modified states to reflect saved state
          document.getElementById('krows').querySelectorAll('.kb-btn').forEach(function(btn){
            btn.classList.toggle('modified',btn.dataset.code!==btn.dataset.default);
          });
          var btn2=document.getElementById('btnSaveKeys');
          btn2.textContent='Saved';btn2.style.background='#166534';
          setTimeout(function(){btn2.textContent='Save';btn2.style.background='';},1500);
          showToast('Key bindings saved');
        }
        function closeKeys(){document.getElementById('mbg').classList.remove('vis');keysWorldId=null;if(_cap)_cancelCap();}
        function openUpdModal(){
          document.getElementById('upd-overlay').classList.add('vis');
          document.getElementById('updNav').classList.remove('vis');
        }
        function closeUpdModal(){
          document.getElementById('upd-overlay').classList.remove('vis');
          document.getElementById('updNav').classList.add('vis');
        }
        </script>
        <div id="upd-overlay">
          <div id="upd-card">
            <div id="upd-card-head">
              <span id="upd-card-label">&#11088; Update ready</span>
              <button id="upd-card-close" onclick="closeUpdModal()" title="Dismiss">&#x2715;</button>
            </div>
            <div id="updVer"></div>
            <div id="updNotes"></div>
            <div class="upd-actions">
              <button class="upd-btn-install" id="updBtn" onclick="installUpdate()">Install now</button>
              <button class="upd-btn-later" onclick="closeUpdModal()">Later</button>
            </div>
            <div id="updStatus"></div>
          </div>
        </div>
        </body></html>
        """;
}


