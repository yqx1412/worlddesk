using System.Text.Json;

namespace WorldDesk.Library;

/// <summary>
/// Generates the static HTML shell and the JSON world-data payload
/// that the library window's WebView2 displays.
/// </summary>
public static class LibraryHtml
{
    /// <summary>Static HTML page. Worlds are injected at runtime via PostWebMessageAsString.</summary>
    public static string Build() => Html;

    /// <summary>
    /// Serialise the world list for the page's 'init' message.
    /// Thumbnails are embedded as data URIs so the page works from about:blank.
    /// </summary>
    public static string BuildWorldData(
        IReadOnlyList<WorldEntry> worlds,
        string? activeId,
        Dictionary<string, CheckResult>? checks = null)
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
            };        }).ToArray();

        return JsonSerializer.Serialize(new { type = "init", worlds = items, activeId });
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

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

    // ── HTML ──────────────────────────────────────────────────────────────────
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
          overflow:hidden;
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
        /* remove button */
        .rm{
          display:none;background:none;border:none;color:#475569;
          font-size:.7rem;cursor:pointer;padding:.08rem .14rem;line-height:1;flex-shrink:0;
        }
        .card:hover .rm{display:block;}
        .rm:hover{color:#ef4444;}
        /* empty state */
        .empty{
          grid-column:1/-1;text-align:center;padding:3rem 1rem;color:#2d3748;
        }
        .empty h3{font-size:.92rem;font-weight:500;margin-bottom:.3rem;color:#3d4e63;}
        .empty p{font-size:.78rem;}
        </style>
        </head>
        <body>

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
        var worlds=[], activeId=null, tab='l';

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
            + '<div class="th">'+th+'</div>'
            + '<div class="info"><span class="nm">'+esc(w.name)+'</span>'+gp+ck+rm+'</div>'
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
}
