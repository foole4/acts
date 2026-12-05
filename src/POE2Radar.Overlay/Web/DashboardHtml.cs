namespace POE2Radar.Overlay.Web;

/// <summary>
/// Self-contained web dashboard served at <c>GET /</c> by <see cref="ApiServer"/>. One inlined
/// HTML/CSS/JS document — no external assets beyond Google Fonts. The Console tab reads/writes
/// radar/visual settings via <c>/api/settings</c> (the only writes it makes — flags + calibration,
/// never flask/automation); the Filters tab manages watched/hidden lists via <c>/api/watched</c> /
/// <c>/api/hidden</c>; the Dashboard tab polls the same-origin read endpoints (<c>/state</c>,
/// <c>/entities</c>, <c>/landmarks</c>, <c>/api/nav</c>).
/// </summary>
internal static class DashboardHtml
{
    public const string Page = """
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1" />
<title>POE2Radar — Console</title>
<!-- Self-contained: no external fonts/CDNs. Falls back to local system serif/mono fonts. -->
<style>
  :root{
    --bg:#0a0907; --bg2:#100d09; --panel:#15110b; --panel2:#1b1610;
    --line:#3a2f1d; --line-soft:#271f14;
    --ink:#e8dcc2; --ink-dim:#9c8e72; --ink-faint:#6b5f49;
    --gold:#c8a049; --gold-bright:#ecca7e; --gold-deep:#8a6d34;
    --blood:#9c342a; --blood-bright:#d6584a;
    --rare:#f1e36b; --magic:#7f93ff; --unique:#d2641e; --normal:#cdc6b4;
    --good:#79b06a; --poi:#4bb3c4;
    --shadow:0 18px 40px -20px rgba(0,0,0,.9);
  }
  *{box-sizing:border-box}
  html,body{height:100%}
  body{
    margin:0; background:
      radial-gradient(120% 90% at 50% -10%, #1a150d 0%, var(--bg) 55%) fixed,
      var(--bg);
    color:var(--ink);
    font-family:"IBM Plex Mono","Consolas",ui-monospace,monospace;
    font-size:13px; line-height:1.5;
    -webkit-font-smoothing:antialiased;
    overflow:hidden;
  }
  /* grain + vignette atmosphere */
  body::before{
    content:""; position:fixed; inset:0; pointer-events:none; z-index:999;
    background:radial-gradient(120% 120% at 50% 40%, transparent 58%, rgba(0,0,0,.55) 100%);
    mix-blend-mode:multiply;
  }
  body::after{
    content:""; position:fixed; inset:0; pointer-events:none; z-index:998; opacity:.045;
    background-image:url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='160' height='160'%3E%3Cfilter id='n'%3E%3CfeTurbulence type='fractalNoise' baseFrequency='.9' numOctaves='2'/%3E%3C/filter%3E%3Crect width='100%25' height='100%25' filter='url(%23n)'/%3E%3C/svg%3E");
  }

  .shell{display:grid; grid-template-rows:auto 1fr; height:100vh}

  /* ── masthead ── */
  header{
    display:flex; align-items:center; gap:20px; padding:14px 26px;
    border-bottom:1px solid var(--line);
    background:linear-gradient(180deg, rgba(30,24,14,.6), transparent);
  }
  .mark{display:flex; align-items:baseline; gap:12px}
  .mark h1{
    font-family:"Cinzel","Georgia",serif; font-weight:700; font-size:22px; margin:0;
    letter-spacing:.14em; color:var(--gold-bright);
    text-shadow:0 1px 0 #000, 0 0 22px rgba(200,160,73,.25);
  }
  .mark .sub{font-size:10px; letter-spacing:.42em; color:var(--ink-faint); text-transform:uppercase}
  .hgap{flex:1}
  .conn{display:flex; align-items:center; gap:9px; font-size:11px; letter-spacing:.1em; color:var(--ink-dim); text-transform:uppercase}
  .dot{width:9px; height:9px; border-radius:50%; background:var(--blood); box-shadow:0 0 0 0 rgba(214,88,74,.5); }
  .conn.live .dot{background:var(--good); animation:pulse 2.2s infinite}
  @keyframes pulse{0%{box-shadow:0 0 0 0 rgba(121,176,106,.5)}70%{box-shadow:0 0 0 7px rgba(121,176,106,0)}100%{box-shadow:0 0 0 0 rgba(121,176,106,0)}}
  .area-chip{
    font-family:"Cinzel","Georgia",serif; letter-spacing:.08em; color:var(--ink);
    border:1px solid var(--line); padding:5px 14px; border-radius:2px;
    background:var(--panel); font-size:13px;
  }
  .area-chip b{color:var(--gold-bright); font-weight:600}

  /* ── body grid ── */
  .body{display:grid; grid-template-columns:300px 1fr; gap:0; min-height:0}
  aside{
    border-right:1px solid var(--line); padding:22px 22px 0;
    overflow-y:auto; background:linear-gradient(180deg, rgba(20,16,10,.5), transparent 220px);
  }
  main{display:grid; grid-template-rows:auto 1fr; min-height:0; min-width:0}

  /* ── vitals ── */
  .vital{margin-bottom:18px}
  .vital .vlabel{display:flex; justify-content:space-between; font-size:10px; letter-spacing:.18em; text-transform:uppercase; color:var(--ink-dim); margin-bottom:6px}
  .vital .vlabel .num{color:var(--ink); font-weight:600}
  .bar{height:9px; border:1px solid var(--line); background:#0c0a07; border-radius:1px; overflow:hidden; position:relative}
  .bar > i{display:block; height:100%; transition:width .35s ease}
  .bar.hp > i{background:linear-gradient(90deg,#6e1f18,var(--blood-bright))}
  .bar.es > i{background:linear-gradient(90deg,#1f6e63,#33e0c4)}
  .bar.mana > i{background:linear-gradient(90deg,#23306e,var(--magic))}

  .sect{font-family:"Cinzel","Georgia",serif; font-size:12px; letter-spacing:.22em; text-transform:uppercase; color:var(--gold); margin:24px 0 12px; display:flex; align-items:center; gap:10px}
  .sect::after{content:""; flex:1; height:1px; background:linear-gradient(90deg,var(--line),transparent)}

  .kv{display:flex; justify-content:space-between; padding:5px 0; border-bottom:1px dotted var(--line-soft); font-size:12px}
  .kv span:first-child{color:var(--ink-faint); letter-spacing:.04em}
  .kv span:last-child{color:var(--ink); font-weight:500}

  .tally{display:grid; grid-template-columns:1fr 1fr; gap:7px; margin-top:4px}
  .tally .t{border:1px solid var(--line-soft); background:var(--panel); padding:9px 10px; border-radius:2px}
  .tally .t .n{font-size:20px; font-weight:600; color:var(--gold-bright); font-family:"Cinzel","Georgia",serif; line-height:1}
  .tally .t .l{font-size:9px; letter-spacing:.16em; text-transform:uppercase; color:var(--ink-faint); margin-top:4px}

  /* ── zone leveling notes ── */
  .znotes{margin-top:12px; padding:11px 13px; border:1px solid var(--line-soft); border-left:2px solid var(--gold-deep); border-radius:2px; background:var(--panel); white-space:pre-wrap; font-size:11px; line-height:1.5; color:var(--ink-dim); max-height:240px; overflow:auto}
  .znotes .zt{font-family:"Cinzel","Georgia",serif; font-size:11px; letter-spacing:.1em; color:var(--gold-bright); margin-bottom:6px; white-space:normal}

  /* ── tabs ── */
  .tabs{display:flex; gap:2px; padding:14px 26px 0; border-bottom:1px solid var(--line)}
  .tab{
    font-family:"Cinzel","Georgia",serif; font-size:12px; letter-spacing:.16em; text-transform:uppercase;
    color:var(--ink-faint); background:transparent; border:1px solid transparent; border-bottom:none;
    padding:9px 20px; cursor:pointer; border-radius:3px 3px 0 0; position:relative; top:1px;
  }
  .tab:hover{color:var(--ink-dim)}
  .tab.on{color:var(--gold-bright); background:var(--panel); border-color:var(--line); }
  .tab.on::after{content:""; position:absolute; left:0; right:0; bottom:-1px; height:2px; background:var(--panel)}

  .view{overflow:auto; padding:22px 26px; min-height:0}
  .view[hidden]{display:none}
  /* ── atlas tab ── */
  .arow{display:grid; grid-template-columns:minmax(200px,2fr) minmax(120px,1.4fr) 120px; gap:10px; align-items:center;
        padding:5px 10px; border-bottom:1px solid var(--line); font-size:13px}
  .arow.ahead{font-weight:600; color:var(--ink-dim); border-bottom:1px solid var(--line); position:sticky; top:0; background:var(--panel)}
  .arow.val{background:rgba(255,168,38,.07)}
  .arow .acode{font-family:ui-monospace,Consolas,monospace; color:var(--ink)}
  .arow.val .acode{color:var(--gold-bright)}
  .arow .aname{color:var(--ink-dim)}
  .arow .aid{display:inline-block; min-width:22px; color:var(--ink-dim); font-family:ui-monospace,Consolas,monospace}
  .rin{color:#6ee787; font-weight:600} .rno{color:var(--ink-dim); opacity:.5}
  .arow.nrow{grid-template-columns:60px minmax(90px,1fr) minmax(200px,2fr) 130px; cursor:pointer}
  .arow.nrow:hover{background:rgba(255,255,255,.04)}
  .arow.nrow.sel{background:rgba(60,220,255,.16); outline:1px solid var(--edge,#3cdcff)}
  .amono{font-family:ui-monospace,Consolas,monospace; color:var(--ink-dim); font-size:12px}
  .ntag{font-size:10px; font-weight:600; padding:0 6px; border-radius:8px; border:1px solid var(--line); margin-right:3px}
  .ntag.tc{color:#ff9f43;border-color:#a35a00} .ntag.tv{color:var(--ink-dim)} .ntag.tu{color:#6ee787;border-color:#2f6b3f}
  .ntag.tk{color:#73a6ff;border-color:#2a4a80} .ntag.ts{color:#c98bff;border-color:#5a3a80}
  .akind{font-size:11px; font-weight:600; padding:1px 8px; border-radius:10px; border:1px solid var(--line); color:var(--ink-dim)}
  .akind.k-boss{color:#ff7300; border-color:#ff7300} .akind.k-unique{color:#ff9f43; border-color:#a35a00}
  .akind.k-tower{color:#73a6ff; border-color:#2a4a80} .akind.k-merchant{color:#c98bff; border-color:#5a3a80}

  /* ── controls ── */
  .controls{display:flex; flex-wrap:wrap; gap:8px; align-items:center; margin-bottom:16px}
  .chip{
    font-size:11px; letter-spacing:.06em; color:var(--ink-dim);
    border:1px solid var(--line-soft); background:var(--panel); padding:6px 12px; border-radius:14px; cursor:pointer;
    transition:all .15s;
  }
  .chip:hover{border-color:var(--gold-deep); color:var(--ink)}
  .chip.on{background:var(--gold-deep); border-color:var(--gold); color:#1a140a; font-weight:600}
  .chips{display:flex; flex-wrap:wrap; gap:6px; margin:4px 0 12px}
  input[type=search]{
    font-family:inherit; font-size:12px; color:var(--ink); background:#0c0a07;
    border:1px solid var(--line); border-radius:2px; padding:7px 12px; min-width:200px; flex:1;
  }
  input[type=search]:focus{outline:none; border-color:var(--gold-deep)}
  input[type=search]::placeholder{color:var(--ink-faint)}

  /* ── tables ── */
  table{width:100%; border-collapse:collapse; font-size:12px}
  thead th{
    text-align:left; font-weight:500; font-size:10px; letter-spacing:.14em; text-transform:uppercase;
    color:var(--ink-faint); padding:8px 10px; border-bottom:1px solid var(--line); position:sticky; top:-22px;
    background:var(--bg);
  }
  tbody td{padding:7px 10px; border-bottom:1px solid var(--line-soft); white-space:nowrap}
  tbody tr:hover{background:rgba(200,160,73,.05)}
  .meta{color:var(--ink-faint); font-size:11px; max-width:380px; overflow:hidden; text-overflow:ellipsis}
  .rar-Normal{color:var(--normal)} .rar-Magic{color:var(--magic)} .rar-Rare{color:var(--rare)} .rar-Unique{color:var(--unique)}
  .pill{font-size:9px; letter-spacing:.1em; text-transform:uppercase; padding:2px 7px; border-radius:10px; border:1px solid currentColor}
  .friendly{color:var(--good)} .hostile{color:var(--blood-bright)}
  .num-r{text-align:right; color:var(--ink-dim)}
  .hpbar{width:60px; height:6px; border:1px solid var(--line); border-radius:1px; overflow:hidden; display:inline-block; vertical-align:middle}
  .hpbar > i{display:block; height:100%; background:linear-gradient(90deg,#6e1f18,var(--blood-bright))}

  .lm{display:flex; align-items:center; gap:14px; padding:11px 14px; border:1px solid var(--line-soft); border-radius:3px; margin-bottom:8px; background:var(--panel)}
  .lm:hover{border-color:var(--gold-deep)}
  .lm .name{font-family:"Spectral","Georgia",serif; font-size:15px; color:var(--gold-bright); font-style:italic}
  .lm .path{font-size:10px; color:var(--ink-faint); overflow:hidden; text-overflow:ellipsis; white-space:nowrap}
  .lm .dist{margin-left:auto; font-family:"Cinzel","Georgia",serif; color:var(--ink); font-size:14px; flex:none}
  .lm .dist small{color:var(--ink-faint); font-size:9px; letter-spacing:.1em; display:block; text-align:right}

  .empty{color:var(--ink-faint); text-align:center; padding:60px 0; font-style:italic; font-family:"Spectral","Georgia",serif; font-size:15px}
  ::-webkit-scrollbar{width:10px;height:10px}
  ::-webkit-scrollbar-thumb{background:var(--line); border-radius:5px; border:2px solid var(--bg)}
  ::-webkit-scrollbar-track{background:transparent}

  /* ── console / control panel ── */
  .panel-grid{display:grid; grid-template-columns:repeat(auto-fill,minmax(330px,1fr)); gap:22px; align-items:start}
  .card{border:1px solid var(--line); border-radius:4px; background:var(--panel); padding:18px 22px; box-shadow:var(--shadow)}
  .card h3{font-family:"Cinzel","Georgia",serif; font-size:12px; letter-spacing:.2em; text-transform:uppercase; color:var(--gold); margin:0 0 8px}
  .card h3 .tag{color:var(--ink-faint); font-size:10px; letter-spacing:.1em}
  .row{display:flex; align-items:center; justify-content:space-between; gap:16px; padding:11px 0; border-bottom:1px dotted var(--line-soft)}
  .row:last-child{border-bottom:none}
  .row .rl{font-size:12px; color:var(--ink); min-width:0}
  .row .rl small{display:block; color:var(--ink-faint); font-size:10px; letter-spacing:.03em; margin-top:3px; line-height:1.4}
  .sw{position:relative; width:44px; height:23px; flex:none; cursor:pointer; display:inline-block}
  .sw input{opacity:0; width:0; height:0; position:absolute}
  .sw .track{position:absolute; inset:0; background:#0c0a07; border:1px solid var(--line); border-radius:12px; transition:.2s}
  .sw .knob{position:absolute; top:3px; left:3px; width:15px; height:15px; border-radius:50%; background:var(--ink-faint); transition:.2s}
  .sw input:checked ~ .track{background:var(--gold-deep); border-color:var(--gold)}
  .sw input:checked ~ .knob{transform:translateX(21px); background:var(--gold-bright); box-shadow:0 0 9px -1px var(--gold-bright)}
  .numin{font-family:inherit; font-size:12px; color:var(--ink); background:#0c0a07; border:1px solid var(--line); border-radius:2px; padding:6px 9px; width:96px; text-align:right}
  .numin:focus{outline:none; border-color:var(--gold-deep)}
  .ro{color:var(--gold-bright); font-family:"Cinzel","Georgia",serif; font-size:14px}
  .hint-row{color:var(--ink-faint)!important; font-size:11px!important; font-style:italic}
  .saved{font-size:10px; letter-spacing:.18em; text-transform:uppercase; color:var(--good); opacity:0; transition:opacity .3s}
  .saved.show{opacity:1}

  /* ── icon / mechanic style editors ── */
  .stylerow{display:flex; align-items:center; gap:9px; padding:9px 0; border-bottom:1px dotted var(--line-soft); flex-wrap:wrap}
  .stylerow:last-child{border-bottom:none}
  .stylerow .nm{flex:1 1 110px; min-width:90px; font-size:12px; color:var(--ink)}
  .stylerow .sw{width:38px; height:20px}
  .stylerow .sw .knob{width:13px; height:13px}
  .stylerow .sw input:checked ~ .knob{transform:translateX(18px)}
  input[type=color]{width:30px; height:24px; padding:0; border:1px solid var(--line); background:#0c0a07; border-radius:2px; cursor:pointer; flex:none}
  input[type=range].op{width:78px; accent-color:var(--gold); flex:none}
  .opv{font-size:10px; color:var(--ink-faint); width:30px; text-align:right}
  .numin.sz{width:56px}
  .mechrow{border:1px solid var(--line-soft); border-radius:3px; background:var(--panel2); padding:10px 12px; margin-bottom:8px}
  .mechrow .top{display:flex; align-items:center; gap:9px; margin-bottom:8px}
  .mechrow .top input.mname{flex:1; font-family:inherit; font-size:12px; color:var(--ink); background:#0c0a07; border:1px solid var(--line); border-radius:2px; padding:5px 9px}
  .mechrow .matchin{width:100%; font-family:inherit; font-size:11px; color:var(--ink-dim); background:#0c0a07; border:1px solid var(--line); border-radius:2px; padding:5px 9px; margin-bottom:8px}
  .mechrow .ctl{display:flex; align-items:center; gap:9px; flex-wrap:wrap}
  .mcats{display:flex; align-items:center; gap:6px; flex-wrap:wrap; margin-bottom:8px}
  .mcats-lbl{font-size:10px; letter-spacing:.06em; text-transform:uppercase; color:var(--ink-faint); margin-right:2px}
  .mcats-hint{font-size:10px; font-style:italic; color:var(--ink-faint)}
  .catchip{display:inline-flex; align-items:center; font-size:11px; color:var(--ink-dim); background:#0c0a07; border:1px solid var(--line); border-radius:10px; padding:2px 9px; cursor:pointer; user-select:none}
  .catchip:hover{border-color:var(--gold-deep)}
  .catchip.on{color:var(--bg); background:var(--gold); border-color:var(--gold-bright); font-weight:600}
  .catchip input{display:none}
  /* Display-rule rows: collapsed one-line header, expand to the full editor. */
  .drrow{padding:8px 12px}
  .drhead{display:flex; align-items:center; gap:9px; cursor:pointer}
  .drhead .sw{flex:none}
  .drcaret{color:var(--ink-faint); width:10px; font-size:10px; flex:none}
  .drswatch{width:15px; height:15px; flex:none; display:inline-flex}
  .drswatch svg{width:15px; height:15px; display:block}
  .drnm{font-weight:600; color:var(--ink); white-space:nowrap; flex:none; max-width:200px; overflow:hidden; text-overflow:ellipsis}
  .drsum{flex:1 1 auto; min-width:0; color:var(--ink-faint); font-size:11px; white-space:nowrap; overflow:hidden; text-overflow:ellipsis}
  .drbadges{display:inline-flex; gap:4px; flex:none}
  .drbadge{font-size:9px; text-transform:uppercase; letter-spacing:.05em; color:var(--ink-dim); border:1px solid var(--line); border-radius:8px; padding:1px 6px; white-space:nowrap}
  .drbadge.hide{color:var(--blood-bright); border-color:var(--blood)}
  .drrow.off .drnm,.drrow.off .drsum,.drrow.off .drswatch{opacity:.45}
  .drbody{margin-top:10px; padding-top:10px; border-top:1px dotted var(--line-soft)}
  .drbody .top{align-items:center; margin-bottom:8px}
  .drord{display:inline-flex; gap:2px; flex:none}
  .drhead .delbtn{flex:none}
  .ordbtn{font-size:10px; line-height:1; color:var(--ink-dim); background:#0c0a07; border:1px solid var(--line); border-radius:2px; padding:3px 6px; cursor:pointer}
  .ordbtn:hover{color:var(--gold-bright); border-color:var(--gold-deep)}
  .drconds{display:flex; align-items:center; gap:10px; flex-wrap:wrap; margin-bottom:8px}
  .drsel{display:inline-flex; align-items:center; gap:5px; font-size:10px; letter-spacing:.05em; text-transform:uppercase; color:var(--ink-faint)}
  .drsel select{font-family:inherit; font-size:11px; text-transform:none; letter-spacing:0; color:var(--ink); background:#0c0a07; border:1px solid var(--line); border-radius:2px; padding:3px 6px}
  .drsel select:hover{border-color:var(--gold-deep)}
  .drflag{display:inline-flex; align-items:center; gap:5px; font-size:11px; color:var(--ink-dim); cursor:pointer; user-select:none; white-space:nowrap}
  .dr-hideflag{color:var(--blood-bright)}
  .drrow.hideon{opacity:.72}
  .drrow.hideon .iconpick,.drrow.hideon .dr-color,.drrow.hideon .dr-op,.drrow.hideon .dr-size,.drrow.hideon .dr-label,.drrow.hideon .opv{opacity:.4; pointer-events:none}
  /* consolidated HP-bar card: per-rarity grid + shared geometry footer */
  .hpgrid{display:grid; grid-template-columns:30px 64px 1fr 30px 1fr; gap:9px 11px; align-items:center; padding:4px 0 2px}
  .hpgrid input[type=checkbox]{margin:0; justify-self:center}
  .hpgrid .hph{font-size:10px; letter-spacing:.06em; text-transform:uppercase; color:var(--ink-faint); text-align:right}
  .hpgrid .hph:first-child{text-align:left}
  .hpgrid .hpr{font-size:12px; color:var(--ink)}
  .hpgrid .numin{width:100%; min-width:0; padding:5px 8px}
  .hpgrid input[type=color]{width:100%}
  .hpshared{display:flex; gap:16px; flex-wrap:wrap; margin-top:10px; padding-top:11px; border-top:1px dotted var(--line-soft)}
  .hpshared label{display:flex; align-items:center; gap:7px; font-size:11px; color:var(--ink-dim)}
  .hpshared .numin{width:62px}
  .delbtn{font-family:inherit; font-size:11px; color:var(--blood-bright); background:transparent; border:1px solid var(--line); border-radius:2px; padding:4px 9px; cursor:pointer; flex:none}
  .trow-ctl{display:flex; align-items:center; gap:9px; flex:none}

  /* ── SVG icon picker (replaces the plain shape <select>): a button showing the chosen icon's
       silhouette + name, opening a shared popup grid of icon previews. ── */
  .iconpick{display:inline-flex; align-items:center; gap:6px; min-width:104px; background:#0c0a07; border:1px solid var(--line); border-radius:2px; padding:3px 7px; cursor:pointer; flex:none}
  .iconpick:hover{border-color:var(--gold-deep)}
  .iconpick .ipreview{width:15px; height:15px; flex:none; display:inline-flex; color:var(--ink)}
  .iconpick .ipreview svg{width:15px; height:15px; display:block}
  .iconpick .ipname{font-size:11px; color:var(--ink); white-space:nowrap; overflow:hidden; text-overflow:ellipsis}
  .iconpick .ipcar{margin-left:auto; color:var(--ink-faint); font-size:8px}
  #iconPop{position:fixed; z-index:1000; display:none; background:var(--panel2); border:1px solid var(--gold-deep); border-radius:4px; box-shadow:var(--shadow); padding:8px; max-height:300px; overflow:auto}
  #iconPop.open{display:block}
  /* Add-rule picker modal: browse live entities + terrain tiles. */
  #pickPop{position:fixed; inset:0; z-index:1100; display:none; background:rgba(0,0,0,.62); padding:6vh 4vw}
  #pickPop.open{display:flex; justify-content:center; align-items:flex-start}
  #signPop, #lootPop{position:fixed; inset:0; z-index:1200; display:none; background:rgba(0,0,0,.62); padding:8vh 4vw}
  #signPop.open, #lootPop.open{display:flex; justify-content:center; align-items:flex-start}
  #signPop .picknm, #lootPop .picknm{max-width:none; flex:1}
  .signadd{display:flex; gap:8px; padding:12px 14px; border-top:1px solid var(--line); align-items:center}
  .signadd input,.signadd select{font-family:inherit; font-size:13px; color:var(--ink); background:#0c0a07; border:1px solid var(--line); border-radius:3px; padding:8px 10px}
  .signadd input{flex:1; min-width:0}
  .signfoot{display:flex; gap:8px; justify-content:flex-end; padding:12px 14px; border-top:1px solid var(--line)}
  .signbtn{font-family:inherit; font-size:14px; font-weight:600; letter-spacing:.04em; color:#1a140a; background:var(--gold); border:1px solid var(--gold-bright); border-radius:4px; padding:9px 18px; cursor:pointer}
  .signbtn:hover{filter:brightness(1.08)}
  .signprev{font-size:13px; color:var(--ink); line-height:1.5; padding:4px 0 2px}
  .signfile{font-size:11px; color:var(--ink-faint); word-break:break-all; padding-bottom:6px}
  .lootsec{border:1px solid var(--line-soft); border-radius:4px; margin:8px 12px; background:#100e0a}
  .lootsec summary{cursor:pointer; padding:8px 12px; color:var(--gold-bright)}
  .lootsec .body{padding:0 8px 8px}
  .pickbox{display:flex; flex-direction:column; width:min(760px,100%); max-height:88vh; background:var(--panel); border:1px solid var(--gold-deep); border-radius:6px; box-shadow:var(--shadow); overflow:hidden}
  .pickhead{display:flex; align-items:center; gap:10px; padding:12px 14px; border-bottom:1px solid var(--line)}
  .pickhead #pickSearch{flex:1; font-family:inherit; font-size:13px; color:var(--ink); background:#0c0a07; border:1px solid var(--line); border-radius:3px; padding:8px 11px}
  .pickkinds{display:inline-flex; gap:3px}
  .pickclose{font-size:13px; color:var(--ink-dim); background:transparent; border:1px solid var(--line); border-radius:3px; padding:6px 10px; cursor:pointer}
  .pickclose:hover{color:var(--blood-bright); border-color:var(--blood)}
  .picklist{overflow:auto; padding:4px 0}
  .pickrow{display:flex; align-items:center; gap:10px; padding:7px 14px; cursor:pointer; border-bottom:1px dotted var(--line-soft)}
  .pickrow:hover{background:var(--panel2)}
  .pickbadge{flex:none; font-size:9px; text-transform:uppercase; letter-spacing:.05em; color:var(--ink-dim); background:#0c0a07; border:1px solid var(--line); border-radius:8px; padding:2px 7px; min-width:58px; text-align:center}
  .pickbadge.tile{color:var(--poi); border-color:var(--poi)}
  .pickbadge.entity{color:var(--gold)}
  .pickbadge.mod{color:#26d9c0; border-color:#1c9e8c}
  .pickcount{flex:none; font-size:10px; color:var(--ink-dim); font-family:"Cinzel","Georgia",serif}
  .picknm{flex:none; font-weight:600; color:var(--ink); max-width:230px; overflow:hidden; text-overflow:ellipsis; white-space:nowrap}
  .picksub{flex:1; min-width:0; color:var(--ink-faint); font-size:11px; overflow:hidden; text-overflow:ellipsis; white-space:nowrap}
  .pickrar{flex:none; font-size:10px; color:var(--rare)}
  .pickempty{padding:24px 14px; color:var(--ink-faint); font-style:italic; text-align:center}
  .pickfoot{padding:9px 14px; border-top:1px solid var(--line); color:var(--ink-faint); font-size:11px}
  /* Landmarks tab rows */
  .lmrow{display:flex; align-items:center; gap:10px; padding:6px 0; border-bottom:1px dotted var(--line-soft)}
  .lmbadge{flex:none; min-width:48px; text-align:center; font-size:9px; text-transform:uppercase; letter-spacing:.05em; color:var(--ink-dim); border:1px solid var(--line); border-radius:8px; padding:2px 6px}
  .lmbadge.user{color:var(--gold); border-color:var(--gold-deep)}
  .lmbadge.hidden{color:var(--blood-bright); border-color:var(--blood)}
  .lmarea{flex:none; min-width:64px; font-size:11px; color:var(--ink-dim); font-family:"Consolas",monospace}
  .lmlabel{flex:none; width:200px}
  .lmpath{flex:1; min-width:0; color:var(--ink-faint); font-size:11px; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; font-family:"Consolas",monospace}
  .lmrow.sup .lmlabel,.lmrow.sup .lmpath{opacity:.5}
  .ipop-grid{display:grid; grid-template-columns:repeat(6,38px); gap:4px}
  .ipop-cell{display:flex; flex-direction:column; align-items:center; justify-content:center; gap:3px; width:38px; height:40px; border:1px solid transparent; border-radius:3px; cursor:pointer; color:var(--ink)}
  .ipop-cell:hover{border-color:var(--gold); background:#0c0a07}
  .ipop-cell.sel{border-color:var(--gold-bright); background:#0c0a07}
  .ipop-cell svg{width:20px; height:20px; display:block}
  .ipop-cell .cn{font-size:7px; line-height:1; color:var(--ink-faint); max-width:36px; overflow:hidden; text-overflow:ellipsis; white-space:nowrap}
  .delbtn:hover{border-color:var(--blood-bright)}
  .addbtn{font-family:"Cinzel","Georgia",serif; font-size:11px; letter-spacing:.1em; color:var(--gold-bright); background:transparent; border:1px dashed var(--gold-deep); border-radius:3px; padding:8px 14px; cursor:pointer; width:100%; margin-top:4px}
  .addbtn:hover{background:rgba(200,160,73,.07)}

  /* ── dashboard nav list ── */
  .navrow{display:flex; align-items:center; gap:12px; padding:9px 12px; border:1px solid var(--line-soft); border-radius:3px; margin-bottom:6px; background:var(--panel); cursor:pointer}
  .navrow:hover{border-color:var(--gold-deep)}
  .navrow.sel{border-color:var(--gold); background:rgba(200,160,73,.07)}
  .navbtn{width:18px; height:18px; flex:none; border:1px solid var(--ink-faint); border-radius:50%; display:flex; align-items:center; justify-content:center; font-size:11px; color:#120d06; line-height:1}
  .navrow:not(.sel) .navbtn{color:var(--ink-faint)}
  .navname{flex:1; min-width:0; color:var(--ink); overflow:hidden; text-overflow:ellipsis; white-space:nowrap; font-family:"Spectral","Georgia",serif; font-size:14px}
  .navrow.sel .navname{color:var(--gold-bright)}
  .navtag{font-size:9px; letter-spacing:.12em; text-transform:uppercase; color:var(--ink-faint); border:1px solid var(--line-soft); border-radius:10px; padding:2px 8px; flex:none}
  .navdist{font-family:"Cinzel","Georgia",serif; color:var(--ink-dim); font-size:13px; min-width:48px; text-align:right; flex:none}
  details.bag{border:1px solid var(--line-soft); border-radius:3px; margin:0 0 8px; background:var(--panel)}
  details.bag summary{cursor:pointer; list-style:none; display:flex; justify-content:space-between; gap:12px; padding:10px 12px; color:var(--ink)}
  details.bag summary::-webkit-details-marker{display:none}
  details.bag summary b{font-family:"Spectral","Georgia",serif; font-weight:600; color:var(--gold-bright)}
  details.bag summary span{color:var(--ink-dim); font-size:12px}
  details.bag .bagitems{padding:0 12px 8px}
  .pluglayout{display:grid; grid-template-columns:240px 1fr; gap:16px; align-items:start}
  .pluglayout input[type=text], .pluglayout input:not([type]){width:100%; box-sizing:border-box; margin-top:6px}
  .rgbox{border:1px solid var(--line-soft); border-radius:3px; padding:10px 12px; margin:0 0 10px; background:var(--panel)}
  .rgrow{display:flex; flex-wrap:wrap; gap:6px; align-items:center; margin:4px 0}
  .rgrow input, .rgrow select{width:auto; margin:0}
  .pluglayout .rgrow input[type=text]{width:150px; margin-top:0}
  .pluglayout .rgrow input.numin{width:72px}
  .rgexpr{width:100%; min-height:68px; box-sizing:border-box; margin-top:6px}
  .rgchips{display:flex; flex-wrap:wrap; gap:4px}
  .rgchip{font-size:11px; border:1px solid var(--line-soft); border-radius:10px; padding:2px 8px; color:var(--ink); background:transparent; cursor:pointer}
  .rghot{font-size:11px; min-width:72px; color:var(--ink-faint)}
  .rghot.rgon{color:#3ddc97}
</style>
</head>
<body>
<a id="updateBanner" href="#" target="_blank" rel="noopener" hidden
   style="display:none;align-items:center;gap:10px;padding:9px 16px;margin:0;background:#e0b341;color:#1a1400;font-weight:600;text-decoration:none">
  <span>&#x2B06; Update available</span><span id="updateMsg" style="font-weight:400"></span><span style="margin-left:auto;text-decoration:underline">Download &rarr;</span>
</a>
<div class="shell">
  <header>
    <div class="mark">
      <h1>POE2RADAR</h1>
    </div>
    <div class="hgap"></div>
    <div class="area-chip" id="areaChip">— <b>·</b></div>
    <div class="conn" id="conn"><span class="dot"></span><span id="connTxt">offline</span></div>
  </header>

  <div class="body">
    <aside>
      <div class="vital">
        <div class="vlabel"><span>Life</span><span class="num" id="hpNum">—</span></div>
        <div class="bar hp"><i id="hpBar" style="width:0"></i></div>
      </div>
      <div class="vital">
        <div class="vlabel"><span>Energy Shield</span><span class="num" id="esNum">—</span></div>
        <div class="bar es"><i id="esBar" style="width:0"></i></div>
      </div>
      <div class="vital">
        <div class="vlabel"><span>Mana</span><span class="num" id="mpNum">—</span></div>
        <div class="bar mana"><i id="mpBar" style="width:0"></i></div>
      </div>

      <div class="sect">Character</div>
      <div class="kv"><span>Name</span><span id="kChar">—</span></div>
      <div class="kv"><span>Level</span><span id="kLvl">—</span></div>

      <div class="sect">Zone</div>
      <div class="kv"><span>Area</span><span id="kAreaName">—</span></div>
      <div class="kv"><span>Area code</span><span id="kArea">—</span></div>
      <div class="kv"><span>Act / Level</span><span id="kAlvl">—</span></div>
      <div class="kv"><span>Map open</span><span id="kMap">—</span></div>
      <div class="kv"><span>Auto-flask</span><span id="kFlask">—</span></div>
      <div class="sect">Run</div>
      <select id="autoMode" style="width:100%;margin:4px 0 6px;background:#0c0a07;color:var(--ink);border:1px solid var(--line);border-radius:3px;padding:6px 8px">
        <option value="automap">AutoMap</option>
        <option value="autofollow">AutoFollower</option>
      </select>
      <button type="button" class="addbtn" id="autoGo">Старт</button>
      <button type="button" class="addbtn" id="autoSkip">Пропустить шаг</button>
      <button type="button" class="addbtn" id="openMarks">Редактор Landmarks</button>
      <div id="autoSide" class="znotes" style="display:block;margin-top:6px">—</div>
      <div id="zoneNotes" class="znotes" hidden></div>

      <div class="sect">Census</div>
      <div class="tally">
        <div class="t"><div class="n" id="cEnt">0</div><div class="l">Entities</div></div>
        <div class="t"><div class="n" id="cPoi">0</div><div class="l">Points of Int.</div></div>
        <div class="t"><div class="n" id="cMon">0</div><div class="l">Monsters</div></div>
        <div class="t"><div class="n" id="cLm">0</div><div class="l">Landmarks</div></div>
      </div>

      <div id="monoCard" hidden>
        <div class="sect">Monolith Rewards</div>
        <div id="monoList" class="znotes" style="display:block"></div>
      </div>

      <div style="height:24px"></div>
    </aside>

    <main>
      <div class="tabs">
        <button class="tab on" data-tab="filters">Rules</button>
        <button class="tab" data-tab="landmarks">Landmarks</button>
        <button class="tab" data-tab="atlas">Atlas</button>
        <button class="tab" data-tab="value">Item Value</button>
        <button class="tab" data-tab="inventory">Inventory</button>
        <button class="tab" data-tab="plugins">Plugins</button>
        <button class="tab" data-tab="automap">AutoMap</button>
        <button class="tab" data-tab="autofollow">AutoFollower</button>
        <button class="tab" data-tab="campaign">Act Settings</button>
        <button class="tab" data-tab="settings">Settings</button>
      </div>

      <section class="view" data-view="filters">
        <div class="panel-grid">
          <div class="card" style="grid-column:1/-1">
            <h3>Display Rules <span class="tag">&middot; one ordered ruleset &mdash; first match wins</span></h3>
            <div class="row"><div class="rl hint-row">The single source of truth for how every entity draws. Each entity is matched <b>top&ndash;to&ndash;bottom</b>; the <b>first enabled rule that matches</b> decides everything &mdash; its icon &amp; color, whether it&rsquo;s hidden, whether it shows an HP bar, and whether it&rsquo;s auto-pathed. Reorder with &#9650;/&#9660; to change precedence. A rule matches on any mix of <i>type, metadata terms, monster mods (auras/buffs), rarity, reaction, life, chest/POI/encounter state</i>; a blank condition means &ldquo;any&rdquo;. No more conflicting filters &mdash; if two rules could match, the higher one wins.</div></div>
            <div id="drList"></div>
            <div class="controls" style="margin:8px 0 0">
              <button class="addbtn" id="drPick" style="width:auto;margin:0;padding:9px 16px">+ Add from game data…</button>
              <button class="addbtn" id="drAdd" style="width:auto;margin:0;padding:9px 16px">+ Add blank rule</button>
            </div>
          </div>
          <div class="card" style="grid-column:1/-1">
            <h3>Hidden <span class="tag">&middot; cull entirely from radar, list &amp; nav</span></h3>
            <div class="row"><div class="rl hint-row">A stronger cut than a Hide rule: entities whose metadata contains a pattern (or matches a <code>*</code>/<code>?</code> glob) are removed <i>everywhere</i> &mdash; overlay, entity list, and navigation &mdash; before the display rules even run.</div></div>
            <div id="hideList" class="controls" style="margin:8px 0 14px"></div>
            <div class="controls" style="margin:0">
              <input type="search" id="hidePattern" placeholder="pattern or glob to hide (e.g. AbyssCrack, *Daemon*)">
              <button class="addbtn" id="hideAdd" style="width:auto;margin:0;padding:8px 16px">+ Hide</button>
            </div>
          </div>
        </div>
        <div style="margin-top:18px; height:14px"><span class="saved" id="savedMsgF">&#10003; saved to config</span></div>
      </section>

      <section class="view" data-view="landmarks" hidden>
        <div class="panel-grid">
          <div class="card" style="grid-column:1/-1">
            <h3>Landmarks <span class="tag">&middot; curated map labels &mdash; view, fix, share</span></h3>
            <div class="row"><div class="rl hint-row">The built-in &ldquo;known&rdquo; map features (boss arenas, exits, loot, waypoints&hellip;), labelled per area. Rename a wrong label, add your own, or hide a bad entry. <b>Export</b> a corrected list to share or submit for baking into a release; <b>Import</b> to load one. (For how a tile <i>draws</i> — icon/color/hide — use a Tile rule on the Rules tab; this is just the labels.)</div></div>
            <div class="controls" style="margin:6px 0 12px">
              <input type="search" id="lmSearch" placeholder="filter by area / tile / label…">
              <button class="chip on" id="lmAreaOnly">This area only</button>
              <span style="flex:1"></span>
              <button class="addbtn" id="lmImport" style="width:auto;margin:0;padding:8px 14px">Import…</button>
              <button class="addbtn" id="lmExport" style="width:auto;margin:0;padding:8px 14px">Export</button>
            </div>
            <div id="lmList"></div>
            <div class="mechrow">
              <div class="top">
                <input class="mname" id="lmArea" placeholder="area (e.g. P2_3, or *)" style="max-width:150px">
                <input class="mname" id="lmPat" placeholder="tile path / pattern">
                <input class="mname" id="lmLabel" placeholder="label">
                <button class="addbtn" id="lmAdd" style="width:auto;margin:0;padding:8px 16px">+ Add</button>
              </div>
            </div>
          </div>
        </div>
        <div style="margin-top:18px; height:14px"><span class="saved" id="savedMsgL">&#10003; saved to config</span></div>
      </section>

      <section class="view" data-view="inventory" hidden>
        <div class="panel-grid">
          <div class="card" style="grid-column:1/-1">
            <h3>Inventory <span class="tag">&middot; slots that currently hold an item</span></h3>
            <div class="row"><div class="rl hint-row">Each inventory is folded. Open one to see its slots. Stash grids the client has already loaded are in this list too. Empty inventories are omitted.</div></div>
            <div id="invList"></div>
          </div>
        </div>
      </section>

      <section class="view" data-view="automap" hidden>
        <div class="panel-grid">
          <div class="card" style="grid-column:1/-1">
            <h3>AutoMap <span class="tag">&middot; один хоткей, один шаг</span></h3>
            <div class="row"><div class="rl hint-row">Один хоткей на все шаги. Старт в боковом меню включает нужные плагины, Стоп возвращает их как было. Пока AutoMap включён, хоткей запускает текущий шаг. Повтор во время шага останавливает его. После «Готово» следующее нажатие запускает следующий шаг. F8 включён, окно игры в фокусе.</div></div>
            <div class="kv"><span>Сейчас</span><span id="autoStatus">—</span></div>
            <ol id="autoSteps" style="margin:10px 0 14px 18px;line-height:1.7">
              <li>Взять карту</li>
              <li>Запустить атлас и войти в портал</li>
              <li>Бежать к Boss, по пути ReAgent и лут</li>
              <li>Подойти к уникальному монстру</li>
              <li>Бой с боссом</li>
              <li>Подобрать лут</li>
              <li>Выход в Hideout</li>
              <li>Очистить сумку</li>
            </ol>
            <div id="autoFields" style="margin-top:12px"></div>
          </div>
        </div>
      </section>

      <section class="view" data-view="autofollow" hidden>
        <div class="panel-grid">
          <div class="card" style="grid-column:1/-1">
            <h3>AutoFollower <span class="tag">&middot; группа на сервере</span></h3>
            <div class="row"><div class="rl hint-row">Программа сама держит связь с сервером и показывает, кто в сети. Роль и галочка администратора задаются здесь. Администратор собирает группы: один ведущий и до пяти следователей. Старт в боковом меню включает логику на этом компьютере. Ведущий жмёт свои хоткеи — сервер передаёт команду только его группе. Сам ведущий эти действия не выполняет. Следователь бежит за ведущим своей группы.</div></div>
            <div class="kv"><span>Связь</span><span id="partyLink">—</span></div>
            <div class="kv"><span>Сейчас</span><span id="partyRole">—</span></div>
            <div id="partyFields" style="margin-top:12px"></div>
            <div class="sect" style="margin-top:14px">Кто подключён</div>
            <div id="partyRoster"></div>
            <div id="partyAdmin" style="margin-top:12px"></div>
          </div>
        </div>
      </section>

      <section class="view" data-view="campaign" hidden>
        <div class="panel-grid">
          <div class="card" style="grid-column:1/-1">
            <h3>Act Settings</h3>
            <fieldset id="actSettingsForm" disabled style="border:0;padding:0;margin:0;min-width:0">
              <div class="controls" style="flex-wrap:wrap">
                <label><input type="checkbox" data-act-opt="enabled"> Подсказки в игре</label>
                <label><input type="checkbox" data-act-opt="routes"> Только маршруты кампании</label>
                <label><input type="checkbox" data-act-opt="bonuses"> Постоянные бонусы</label>
                <label><input type="checkbox" data-act-opt="sideQuests"> Побочные квесты</label>
                <label><input type="checkbox" data-act-opt="vendor"> Торговцы при повышении уровня</label>
                <label><input type="checkbox" data-act-opt="levelAdvice"> Темп прокачки</label>
                <label>Язык подсказок <select data-act-opt="language"><option value="ru">RU</option><option value="en">EN</option></select></label>
              </div>
              <div class="row">
                <label class="rl" for="actLog">Client.txt</label>
                <input id="actLog" type="text" data-act-opt="logPath" style="width:100%" spellcheck="false">
                <button id="actSave">Сохранить путь</button>
              </div>
            </fieldset>
            <div id="actLive" class="znotes" style="display:block;white-space:pre-wrap"></div>
            <div id="actMessage" role="status"></div>
          </div>
          <div class="card" style="grid-column:1/-1">
            <h3>Маршрут и награды</h3>
            <div class="controls">
              <select id="actPage" aria-label="Акт">
                <option value="0">Текущая зона</option>
                <option value="1">Акт 1</option><option value="2">Акт 2</option>
                <option value="3">Акт 3</option><option value="4">Акт 4</option>
              </select>
              <label><input id="actOnlyPoints" type="checkbox"> Только очки умений</label>
              <span id="actPoints"></span>
            </div>
            <div id="actChecklist"></div>
          </div>
          <div class="card" style="grid-column:1/-1">
            <h3>Path of Building 2</h3>
            <div class="row">
              <input id="actBuildCode" type="text" placeholder="https://pobb.in/… или код экспорта PoB2" style="width:100%" spellcheck="false">
              <button id="actImport">Импорт</button><button id="actClearBuild">Очистить</button>
            </div>
            <div class="controls"><select id="actSpec" aria-label="Вариант дерева"></select><span id="actBuildInfo"></span></div>
            <div id="actTree" style="max-width:900px"></div>
            <div class="row"><span id="actNodeInfo"></span><button id="actUnpin">Убрать отметку с HUD</button></div>
            <h3>Атлас</h3>
            <label for="actAtlasNotes">Твой порядок прокачки Атласа · первые 5 строк показываются при открытии Атласа</label>
            <textarea id="actAtlasNotes" maxlength="3000" rows="4" style="width:100%"></textarea>
            <button id="actSaveAtlas">Сохранить заметки Атласа</button>
          </div>
        </div>
      </section>

      <section class="view" data-view="plugins" hidden>
        <div class="panel-grid">
          <div class="card" style="grid-column:1/-1">
            <h3>Plugins <span class="tag">&middot; enable and edit, applied immediately</span></h3>
            <div class="pluglayout">
              <div id="plugList"></div>
              <div id="plugDetail"></div>
            </div>
          </div>
        </div>
      </section>

      <section class="view" data-view="atlas" hidden>
        <div class="panel-grid">
          <div class="card" style="grid-column:1/-1">
            <h3 style="display:flex;align-items:center;gap:10px">Atlas
              <span class="tag" id="atlasStatus">&mdash;</span>
              <span style="flex:1"></span>
              <button class="chip" id="atlasRefresh" title="Re-read the open Atlas">&#8635; Refresh</button>
              <button class="chip" id="atlasHelp" title="How it works" style="width:28px;padding:6px 0;text-align:center">?</button>
            </h3>

            <!-- help popover (collapsed by default) -->
            <div id="atlasHelpBox" hidden class="hint-row" style="margin:0 0 10px;padding:9px 11px;border:1px solid var(--line);border-radius:6px;line-height:1.6">
              Open the Atlas in-game, then <b>Refresh</b>. Each row is a map type or rolled content read from memory.
              Per row toggle <b>&#9745; Highlight</b> (ring it in-game), <b style="color:#3ddc97">&#8674; Nav</b> (draw a route to it),
              <b style="color:#e0b341">&#10148; Arrow</b> (edge pointer when off-screen) &mdash; independent. Click any column header to sort.
              Hover a tile in-game + press <b>F10</b> to inspect it.
            </div>

            <!-- quick presets -->
            <div class="controls" id="atlasPresets" style="gap:6px;margin:0 0 8px;flex-wrap:wrap">
              <span class="hint-row" style="opacity:.7;margin-right:2px">Quick&nbsp;set:</span>
              <button class="chip" data-preset="citadels">&#9733; Citadels</button>
              <button class="chip" data-preset="deadly">&#9760; Deadly Boss</button>
              <button class="chip" data-preset="bosses">Bosses</button>
              <button class="chip" data-preset="towers">Towers</button>
              <button class="chip" data-preset="uniques">Uniques</button>
            </div>

            <!-- display options (#3 declutter / #5 content icons) — persisted via /api/settings -->
            <div class="controls" id="atlasOpts" style="gap:14px;margin:0 0 8px;flex-wrap:wrap;font-size:12px">
              <label title="Hide maps you've already completed (declutter)"><input type="checkbox" data-atset="atlasHideCompleted"> Hide completed</label>
              <label title="Hide maps you can run right now"><input type="checkbox" data-atset="atlasHideAccessible"> Hide accessible</label>
              <label title="Draw in-game content art above tracked + fogged maps"><input type="checkbox" data-atset="atlasShowContentIcons"> Content icons</label>
              <label title="Content icon size (px)">Icon size <input type="number" data-atset="atlasContentIconSize" min="12" max="64" step="1" style="width:56px"></label>
              <label title="Spacing of the directional arrows along routes">Arrow spacing <input type="number" data-atset="atlasRouteArrowSpacing" min="1.5" max="18" step="0.5" style="width:56px"></label>
            </div>

            <!-- active rules (removable chips) -->
            <div id="atlasActive" style="margin:0 0 8px"></div>

            <!-- group filter + search -->
            <div class="controls" style="gap:6px;margin:0 0 8px;flex-wrap:wrap">
              <button class="chip on" data-group="all">All</button>
              <button class="chip" data-group="Kind">Kind</button>
              <button class="chip" data-group="Type">Type</button>
              <button class="chip" data-group="Content">Content</button>
              <button class="chip" data-group="Map">Map</button>
              <span style="flex:1"></span>
              <button class="chip" id="atlasHlSelOnly">Active only</button>
              <button class="chip" id="atlasHlClear">Clear all</button>
              <input type="search" id="atlasHlFilter" placeholder="search&hellip;" style="width:160px">
            </div>

            <div id="atlasHlTable" style="max-height:460px;overflow:auto;border:1px solid var(--line);border-radius:6px">
              <span class="hint-row" style="padding:8px;display:block">Open the Atlas in-game + Refresh to list filters.</span>
            </div>
          </div>

          <!-- #7 colour groups: a named set of map names that all draw in one ring/label colour. -->
          <div class="card" style="grid-column:1/-1">
            <h3 style="display:flex;align-items:center;gap:10px">Map colour groups
              <span class="hint-row" style="opacity:.7;font-weight:400">recolour a whole category at once (Citadels, Halls, Uniques&hellip;)</span>
              <span style="flex:1"></span>
              <button class="chip" id="atlasGroupAdd">+ Add group</button>
            </h3>
            <div id="atlasGroups"></div>
          </div>
        </div>
      </section>

      <section class="view" data-view="settings" hidden>
        <div class="panel-grid">
          <div class="card">
            <h3>Radar Display</h3>
            <div class="row"><div class="rl">Show terrain<small>walkable-terrain bitmap</small></div>
              <label class="sw"><input type="checkbox" data-set="showTerrain"><span class="track"></span><span class="knob"></span></label></div>
            <div class="row"><div class="rl">Show player blip<small>blue dot marking your own position</small></div>
              <label class="sw"><input type="checkbox" data-set="showPlayerBlip"><span class="track"></span><span class="knob"></span></label></div>
            <div class="row"><div class="rl">Always show overlay<small>draw even when PoE2 isn&rsquo;t focused (e.g. while tweaking this dashboard); auto-flask stays focus-gated</small></div>
              <label class="sw"><input type="checkbox" data-set="alwaysShowOverlay"><span class="track"></span><span class="knob"></span></label></div>
            <div class="row"><div class="rl">Hide junk entities<small>suppress cosmetic / FX / daemon dots</small></div>
              <label class="sw"><input type="checkbox" data-set="hideJunk"><span class="track"></span><span class="knob"></span></label></div>
            <div class="row"><div class="rl">Navigation paths<small>draw A&#42; routes to selected landmarks</small></div>
              <label class="sw"><input type="checkbox" data-set="showPath"><span class="track"></span><span class="knob"></span></label></div>
            <div class="row"><div class="rl">Curated landmark names<small>community labels (boss / reward / exits)</small></div>
              <label class="sw"><input type="checkbox" data-set="useCuratedLandmarks"><span class="track"></span><span class="knob"></span></label></div>
            <div class="row"><div class="rl">Overlay FPS cap<small>lower = less load on the game; 60 is smooth for a radar (15&ndash;360)</small></div>
              <input class="numin" type="number" step="1" min="15" max="360" data-set="fpsCap"></div>
          </div>
          <div class="card">
            <h3>Monster HP Bars <span class="tag">&middot; by rarity</span></h3>
            <div class="row"><div class="rl hint-row">Toggle the bar on/off per rarity with the <b>On</b> checkbox &mdash; uncheck all to disable HP bars entirely, or leave only the rarities you want. The rest sets the bar <i>geometry</i> per rarity.</div></div>
            <div class="hpgrid">
              <span class="hph">On</span><span class="hph">Rarity</span><span class="hph">Width</span><span class="hph">Border</span><span class="hph">Thick</span>
              <input type="checkbox" data-set="hpBarNormal">
              <span class="hpr">Normal</span>
              <input class="numin" type="number" step="1" min="4" data-hp="widthNormal">
              <input type="color" class="i-color" data-hpcolor="borderColorNormal">
              <input class="numin" type="number" step="0.5" min="0" max="20" data-hp="borderNormal">
              <input type="checkbox" data-set="hpBarMagic">
              <span class="hpr" style="color:var(--magic)">Magic</span>
              <input class="numin" type="number" step="1" min="4" data-hp="widthMagic">
              <input type="color" class="i-color" data-hpcolor="borderColorMagic">
              <input class="numin" type="number" step="0.5" min="0" max="20" data-hp="borderMagic">
              <input type="checkbox" data-set="hpBarRare">
              <span class="hpr" style="color:var(--rare)">Rare</span>
              <input class="numin" type="number" step="1" min="4" data-hp="widthRare">
              <input type="color" class="i-color" data-hpcolor="borderColorRare">
              <input class="numin" type="number" step="0.5" min="0" max="20" data-hp="borderRare">
              <input type="checkbox" data-set="hpBarUnique">
              <span class="hpr" style="color:var(--unique)">Unique</span>
              <input class="numin" type="number" step="1" min="4" data-hp="widthUnique">
              <input type="color" class="i-color" data-hpcolor="borderColorUnique">
              <input class="numin" type="number" step="0.5" min="0" max="20" data-hp="borderUnique">
            </div>
            <div class="hpshared">
              <label>Height<input class="numin" type="number" step="1" min="1" max="30" data-hp="height"></label>
              <label>Offset X<input class="numin" type="number" step="1" data-hp="offsetX"></label>
              <label>Offset Y<input class="numin" type="number" step="1" data-hp="offsetY"></label>
            </div>
            <div class="row"><div class="rl hint-row">Bar fill follows the monster icon color; set border color &amp; thickness per rarity (thickness 0 = no border). Offset Y negative = above the mob.</div></div>
          </div>
          <div class="card">
            <h3>Terrain <span class="tag">&middot; walkable overlay</span></h3>
            <div class="row"><div class="rl">Interior fill<small>wash over walkable cells</small></div>
              <span class="trow-ctl">
                <input type="color" class="i-color" data-tcolor="interiorColor">
                <input type="range" class="op" min="0" max="100" data-topacity="interiorOpacity">
                <span class="opv" data-topv="interiorOpacity">—</span></span></div>
            <div class="row"><div class="rl" style="color:var(--poi)">Wall edge<small>outlines around rooms</small></div>
              <span class="trow-ctl">
                <input type="color" class="i-color" data-tcolor="edgeColor">
                <input type="range" class="op" min="0" max="100" data-topacity="edgeOpacity">
                <span class="opv" data-topv="edgeOpacity">—</span></span></div>
            <div class="row"><div class="rl hint-row">Edits rebuild the terrain bitmap; use &ldquo;Show terrain&rdquo; above to hide it entirely.</div></div>
          </div>
          <div class="card">
            <h3>Map Calibration</h3>
            <div class="row"><div class="rl">Scale multiplier<small>projection scale of the map overlay</small></div>
              <input class="numin" type="number" step="0.01" data-set="scaleMul"></div>
            <div class="row"><div class="rl">Offset X</div><input class="numin" type="number" step="1" data-set="offX"></div>
            <div class="row"><div class="rl">Offset Y</div><input class="numin" type="number" step="1" data-set="offY"></div>
            <div class="row"><div class="rl hint-row">Adjust here &mdash; changes apply live (no in-game hotkeys).</div></div>
          </div>
          <div class="card">
            <h3>Auto-Flask</h3>
            <div class="row"><div class="rl">Life flask triggers on<small>which pool the life flask key watches &mdash; ES is ignored if your build has none</small></div>
              <select class="numin selin" data-set="lifeFlaskMode">
                <option value="Health">Health %</option>
                <option value="EnergyShield">Energy Shield %</option>
                <option value="Either">Either (HP or ES)</option>
              </select></div>
            <div class="row"><div class="rl">Life threshold %<small>tap life flask below this Life %</small></div>
              <input class="numin" type="number" step="1" min="0" max="100" data-set="lifeThresholdPct"></div>
            <div class="row"><div class="rl">ES threshold %<small>tap life flask below this Energy Shield % (ES / Either modes)</small></div>
              <input class="numin" type="number" step="1" min="0" max="100" data-set="esThresholdPct"></div>
            <div class="row"><div class="rl">Mana threshold %<small>tap mana flask below this Mana %</small></div>
              <input class="numin" type="number" step="1" min="0" max="100" data-set="manaThresholdPct"></div>
            <div class="row"><div class="rl">Life flask key</div>
              <input class="numin keyin" type="text" maxlength="1" data-set="lifeKey"></div>
            <div class="row"><div class="rl">Mana flask key</div>
              <input class="numin keyin" type="text" maxlength="1" data-set="manaKey"></div>
            <div class="row"><div class="rl">Life cooldown<small>min ms between life taps</small></div>
              <input class="numin" type="number" step="100" min="0" data-set="lifeCooldownMs"></div>
            <div class="row"><div class="rl">Mana cooldown<small>min ms between mana taps</small></div>
              <input class="numin" type="number" step="100" min="0" data-set="manaCooldownMs"></div>
            <div class="row"><div class="rl hint-row">F8 toggles auto-flask in-game. Status: <span id="flaskState">&mdash;</span></div></div>
          </div>
        </div>
        <div style="margin-top:18px; height:14px"><span class="saved" id="savedMsg">&#10003; saved to config</span></div>
      </section>

      <section class="view" data-view="value" hidden>
        <div class="panel-grid">
          <!-- Shared pricing config: applies to BOTH the ground overlay and the hover chip. -->
          <div class="card" style="grid-column:1/-1">
            <h3>General Pricing <span class="tag">&middot; poe.ninja</span></h3>
            <div class="row"><div class="rl hint-row">These apply to <b>everything priced</b> below &mdash; ground loot, hover, monolith &amp; ritual rewards. Prices come from poe.ninja for the detected league.</div></div>
            <div class="row"><div class="rl">Price league<small>leave blank to auto-detect your league (HC/SC/Standard) from the game</small></div>
              <input class="numin" type="text" id="giLeague" data-gi="league" placeholder="auto-detect" style="width:200px"></div>
            <div class="row"><div class="rl">Low-listing warning<small>flag a price backed by fewer than N live listings with a &ldquo;?&rdquo; (possible mislisting). 0 = never flag</small></div>
              <input class="numin" type="number" step="1" min="0" data-gi="minQuantity"></div>
            <div class="row"><div class="rl hint-row">Pricing status: <span id="priceStatus" style="color:var(--ink-dim)">&mdash;</span></div></div>
          </div>

          <!-- Ground loot value labels. -->
          <div class="card">
            <h3>Ground Loot</h3>
            <div class="row"><div class="rl">Show ground loot value<small>draw a value label over dropped items on the map</small></div>
              <label class="sw"><input type="checkbox" data-gi="enabled"><span class="track"></span><span class="knob"></span></label></div>
            <div class="row"><div class="rl hint-row">Show a label for these categories:</div></div>
            <div class="chips" id="giCats">
              <span class="chip" data-gicat="Uniques">Uniques</span>
              <span class="chip" data-gicat="Currency">Currency</span>
              <span class="chip" data-gicat="Runes">Runes</span>
              <span class="chip" data-gicat="SoulCores">Soul Cores</span>
              <span class="chip" data-gicat="UncutGems">Uncut Gems</span>
              <span class="chip" data-gicat="Essences">Essences</span>
              <span class="chip" data-gicat="Fragments">Fragments</span>
              <span class="chip" data-gicat="Tablets">Tablets</span>
              <span class="chip" data-gicat="Delirium">Delirium</span>
              <span class="chip" data-gicat="Idols">Idols</span>
              <span class="chip" data-gicat="Abyss">Abyss</span>
              <span class="chip" data-gicat="Ritual">Ritual</span>
              <span class="chip" data-gicat="Breach">Breach</span>
              <span class="chip" data-gicat="Expedition">Expedition</span>
            </div>
            <div class="row"><div class="rl hint-row">Minimum value to show, per bucket (Ex) &mdash; drops below the floor are hidden:</div></div>
            <div class="row"><div class="rl">Uniques min<small>hide uniques under this (Ex)</small></div>
              <input class="numin" type="number" step="0.1" min="0" data-gi="uniqueMinEx"></div>
            <div class="row"><div class="rl">Currency min<small>hide currency under this (Ex)</small></div>
              <input class="numin" type="number" step="0.1" min="0" data-gi="currencyMinEx"></div>
            <div class="row"><div class="rl">Other min<small>runes / essences / fragments / … (Ex)</small></div>
              <input class="numin" type="number" step="0.1" min="0" data-gi="otherMinEx"></div>
            <div class="row"><div class="rl">Highlight threshold<small>border/emphasis at or above this value (Ex)</small></div>
              <input class="numin" type="number" step="1" min="0" data-gi="highlightMinEx"></div>
            <div class="row"><div class="rl hint-row">Unidentified uniques reveal their NAME + value; everything else (identified uniques, currency, runes, essences, …) shows the value only.</div></div>
          </div>

          <!-- Hover price chip (any item UI). -->
          <div class="card">
            <h3>On Hover</h3>
            <div class="row"><div class="rl">Show item value on hover<small>a price chip beside the game tooltip in inventory / stash / vendor / reward UIs</small></div>
              <label class="sw"><input type="checkbox" data-hv="enabled"><span class="track"></span><span class="knob"></span></label></div>
            <div class="row"><div class="rl">Highlight threshold<small>emphasize the chip at or above this (stack) value (Ex)</small></div>
              <input class="numin" type="number" step="1" min="0" data-hv="highlightMinEx"></div>
            <div class="row"><div class="rl hint-row">Hovering is explicit intent, so this ignores the ground category toggles &amp; value floors &mdash; any priced item shows. Stacks show the per-unit price and the stack total.</div></div>
          </div>

          <!-- Monolith (expedition) reward overlay — a value/pricing feature, grouped here. -->
          <div class="card">
            <h3>Monolith Rewards <span class="tag">&middot; expedition</span></h3>
            <div class="row"><div class="rl">Enabled<small>read + price runeshape-monolith rewards</small></div>
              <label class="sw"><input type="checkbox" data-mono="enabled"><span class="track"></span><span class="knob"></span></label></div>
            <div class="row"><div class="rl">Min value to show / auto-path<small>hide the monolith entirely (icon, panel, auto-nav) below this (Ex). 0 = show every monolith</small></div>
              <input class="numin" type="number" step="1" min="0" data-mono="minValueEx"></div>
            <div class="row"><div class="rl">Highlight threshold<small>green value tier at or above this (Ex)</small></div>
              <input class="numin" type="number" step="1" min="0" data-mono="highlightMinEx"></div>
            <div class="row"><div class="rl">Hide collected<small>drop monoliths whose reward was already claimed</small></div>
              <label class="sw"><input type="checkbox" data-mono="hideCollected"><span class="track"></span><span class="knob"></span></label></div>
            <div class="row"><div class="rl">Show reward panel<small>the in-overlay nearby-monolith reward list</small></div>
              <label class="sw"><input type="checkbox" data-mono="showPanel"><span class="track"></span><span class="knob"></span></label></div>
            <div class="row"><div class="rl">Show map label<small>draw value + top reward at the icon</small></div>
              <label class="sw"><input type="checkbox" data-mono="showMapLabel"><span class="track"></span><span class="knob"></span></label></div>
          </div>

          <!-- Currency Exchange depth panel — value/pricing feature, grouped here. -->
          <div class="card">
            <h3>Currency Exchange <span class="tag">&middot; Kalguur market</span></h3>
            <div class="row"><div class="rl">Enabled<small>show the order-book depth panel when the exchange is open</small></div>
              <label class="sw"><input type="checkbox" data-ce="enabled"><span class="track"></span><span class="knob"></span></label></div>
            <div class="row"><div class="rl">Max rows<small>ladder rows to show per side</small></div>
              <input class="numin" type="number" step="1" min="1" max="64" data-ce="maxRows"></div>
            <div class="row"><div class="rl hint-row">When the in-game Currency Exchange is open, a top-right panel lists the best offered/wanted ratios + depth (the best row of each side is highlighted).</div></div>
          </div>
        </div>
        <div style="margin-top:18px; height:14px"><span class="saved" id="savedMsg2">&#10003; saved to config</span></div>
      </section>

    </main>
  </div>
</div>

<div id="markPop" style="display:none;position:fixed;inset:0;background:rgba(0,0,0,.72);z-index:40">
  <div style="position:absolute;inset:24px;background:#16130f;border:1px solid var(--line);border-radius:8px;display:flex;flex-direction:column;min-height:0">
    <div style="display:flex;align-items:center;gap:10px;padding:10px 12px;border-bottom:1px solid var(--line)">
      <b style="font-family:Cinzel,Georgia,serif;color:var(--gold-bright)">Редактор Landmarks</b>
      <span id="markTitle" style="opacity:.8"></span>
      <button type="button" class="addbtn" id="markClose" style="margin-left:auto;width:auto">Закрыть</button>
    </div>
    <div style="display:flex;gap:12px;padding:10px;min-height:0;flex:1">
      <canvas id="markMap" style="flex:1;min-width:0;background:#0c0a07;border-radius:6px"></canvas>
      <div style="width:280px;overflow:auto">
        <div class="hint-row">Клик по цветной точке переименовывает тайл — это имя живёт и на следующей такой же карте. Клик по земле ставит точку на этой раскладке. Имя из списка ниже Radar считает боссом, если оно отмечено в AutoMap.</div>
        <input id="markName" placeholder="Имя, например Boss" style="width:100%;margin:8px 0;box-sizing:border-box;background:#0c0a07;color:var(--ink);border:1px solid var(--line);border-radius:3px;padding:6px 8px">
        <label class="drflag"><input type="radio" name="markScope" value="area" checked> Эта карта</label>
        <label class="drflag"><input type="radio" name="markScope" value="all"> Общее имя</label>
        <button type="button" class="addbtn" id="markAdd">Добавить цель</button>
        <div id="markHint" class="hint-row"></div>
        <div class="sect">Эта карта</div>
        <div id="markHere"></div>
        <div class="sect">Общие имена</div>
        <div id="markAll"></div>
      </div>
    </div>
  </div>
</div>
<script>
const $ = s => document.querySelector(s);
const $$ = s => [...document.querySelectorAll(s)];
let state=null, zone=null;
let activeTab='filters';
let atlasData=null, atlasView='region', atlasSel=new Set(), atlasHl=null, atlasNav=null, atlasArrow=null, atlasHlSelOnly=false, atlasGroup='all';

/* ── tabs ── */
$$('.tab').forEach(t=>t.onclick=()=>{
  activeTab=t.dataset.tab;
  $$('.tab').forEach(x=>x.classList.toggle('on',x===t));
  $$('.view').forEach(v=>v.hidden = v.dataset.view!==activeTab);
  if(activeTab==='settings') loadSettings();
  if(activeTab==='value'){ loadSettings(); pollPrices(); }
  if(activeTab==='filters') loadFilters();
  if(activeTab==='landmarks') loadLandmarks();
  if(activeTab==='atlas'){ if(!atlasData) loadAtlas(); else renderAtlas(); }
  if(activeTab==='inventory') loadInventory();
  if(activeTab==='plugins') loadPlugins();
  if(activeTab==='campaign'&&!actPending) loadCampaign(!actSettingsReady);
});

/* ── Campaign guide ── */
let actCatalog=[], actBuild=null, actSnapshot=null, actRevision='', actLoad=null;
let actSettingsReady=false, actWrites=Promise.resolve(), actPending=0;
const actMessage=t=>{ $('#actMessage').textContent=t; };
async function actPost(body){
  const r=await fetch('/api/campaign',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(body)});
  const result=await r.json();
  if(!r.ok) throw new Error(result.error||'Ошибка');
}
async function loadCampaign(full=false){
  if(actLoad){
    if(!full)return actLoad;
    await actLoad;
  }
  actLoad=readCampaign(full);
  try{await actLoad;}finally{actLoad=null;}
}
async function readCampaign(full){
  try{
    const data=await getJSON('/api/campaign'+(full?'?catalog=1':''));
    if(full){
      actCatalog=data.catalog; actBuild=data.build;
      if(!actSettingsReady){
        $$('[data-act-opt]').forEach(x=>{
          if(x.type==='checkbox') x.checked=data.options[x.dataset.actOpt];
          else x.value=data.options[x.dataset.actOpt];
        });
        $('#actLog').placeholder=data.defaultLog;
        $('#actSettingsForm').disabled=false;
        actSettingsReady=true;
      }
      $('#actAtlasNotes').value=data.atlasNotes||'';
      const spec=$('#actSpec'); spec.replaceChildren();
      (actBuild?.specs||[]).forEach((item,i)=>spec.add(new Option(item.title,i)));
      if(actBuild) spec.value=actBuild.activeSpec;
      renderCampaignTree();
    }
    actSnapshot=data;
    renderCampaign();
  }catch(err){ if(full) actMessage(err.message||'Панель кампании недоступна'); }
}
function renderCampaign(){
  if(!actSnapshot) return;
  const {view,completed,options,version,pinnedNode}=actSnapshot;
  const ru=options.language==='ru', done=new Set(completed);
  const area=view?.zone||'';
  const lines=[view?.character ? view.character+' · '+view.level+' / '+view.areaLevel+' · '+area : 'Кампания '+version];
  lines.push(options.enabled
    ? (view?.act ? (ru?'Подсказки включены':'Hints enabled')
      : view?.zoneCode ? (ru?'Зона вне актов 1–4':'Area outside Acts 1–4')
      : (ru?'Подсказки включены · ожидаем данные зоны':'Hints enabled · waiting for area data'))
    : (ru?'Подсказки выключены':'Hints disabled'));
  if(view) lines.push(...view.lines.slice(1),view.logStatus+(view.logZone?' · '+view.logZone:''),ru
    ? 'Готовые линии: '+view.readyIds.length+' / '+view.targetIds.length
    : 'Routes ready: '+view.readyIds.length+' / '+view.targetIds.length);
  $('#actLive').textContent=lines.join('\n');
  $('#actNodeInfo').textContent=pinnedNode?'HUD · '+pinnedNode:'Нажми на узел, чтобы закрепить его в игре';
  const act=Number($('#actPage').value), pointsOnly=$('#actOnlyPoints').checked;
  const entries=actCatalog.filter(s=>(act?s.act===act:view&&s.zones.includes(view.zoneCode))&&(!pointsOnly||s.points>0));
  const pointSteps=actCatalog.filter(s=>s.points>0&&(!act||s.act===act));
  $('#actPoints').textContent=pointSteps.reduce((n,s)=>n+(done.has(s.id)?s.points:0),0)+' / '+pointSteps.reduce((n,s)=>n+s.points,0)+' SP';
  const revision=JSON.stringify([view?.character,options.enabled,ru,entries.map(s=>[s.id,done.has(s.id)])]);
  if(revision===actRevision)return;
  actRevision=revision;
  const checklist=$('#actChecklist'); checklist.replaceChildren();
  for(const step of entries){
    const label=document.createElement('label'); label.className='row'; label.style.alignItems='flex-start';
    const input=document.createElement('input'); input.type='checkbox'; input.checked=done.has(step.id); input.disabled=!view?.character||!options.enabled;
    input.onchange=()=>actAction({character:view.character,step:step.id,done:input.checked},false);
    const copy=document.createElement('span');
    const heading=document.createElement('strong'); heading.textContent=step.title+(step.points?'  +'+step.points+' SP':'');
    const details=document.createElement('div'); details.textContent=ru?step.ru:step.en;
    copy.append(heading,details); label.append(input,copy); checklist.append(label);
  }
}
function actAction(body,full){
  actPending++;
  actWrites=actWrites.then(async()=>{
    try{
      if(actLoad)await actLoad;
      try{
        await actPost(body);
        actMessage('Сохранено');
      }catch(err){
        actMessage('Не удалось сохранить. '+err.message);
      }
      actRevision='';
      await loadCampaign(full);
    }finally{actPending--;}
  });
  return actWrites;
}
function renderCampaignTree(){
  const host=$('#actTree'), spec=actBuild?.specs[Number($('#actSpec').value)];
  host.replaceChildren();
  $('#actBuildInfo').textContent=spec?actBuild.className+' · '+spec.version+' · '+spec.allocated.length+' узлов':'';
  if(!spec)return;
  const wanted=new Set(spec.allocated);
  const nodes=(actBuild.trees[spec.version]||[]).filter(n=>wanted.has(n.id));
  if(!nodes.length){host.textContent='Координаты для этой версии дерева отсутствуют. ID: '+spec.allocated.join(', ');return;}
  const ns='http://www.w3.org/2000/svg', svg=document.createElementNS(ns,'svg');
  const byId=new Map(nodes.map(n=>[n.id,n]));
  const points=axis=>nodes.map(n=>n[axis]);
  const x=Math.min(...points('x')),y=Math.min(...points('y'));
  svg.setAttribute('viewBox',[x-260,y-260,Math.max(...points('x'))-x+520,Math.max(...points('y'))-y+520].join(' '));
  svg.style.cssText='width:100%;height:430px;background:#12151c;border-radius:8px';
  function shape(name,attrs,parent=svg){
    const el=document.createElementNS(ns,name);
    Object.entries(attrs).forEach(([k,v])=>el.setAttribute(k,v)); parent.append(el); return el;
  }
  const edges=new Set();
  for(const n of nodes) for(const id of n.links){
    const to=byId.get(id), key=Math.min(id,n.id)+':'+Math.max(id,n.id);
    if(!to||edges.has(key))continue;
    edges.add(key);
    shape('line',{x1:n.x,y1:n.y,x2:to.x,y2:to.y,stroke:'#586377','stroke-width':1.5,'vector-effect':'non-scaling-stroke'});
  }
  for(const n of nodes){
    const g=shape('g',{transform:'translate('+n.x+' '+n.y+')',tabindex:0,role:'button','aria-label':n.name});
    shape('circle',{r:48,fill:'#ffc87a',stroke:'#191c25','stroke-width':1,'vector-effect':'non-scaling-stroke'},g);
    shape('title',{},g).textContent=n.name+'\n'+n.description;
    g.style.cursor='pointer';
    g.onclick=()=>actAction({pin:n.name},false);
    g.onkeydown=e=>{if(e.key==='Enter'||e.key===' '){e.preventDefault();g.onclick();}};
  }
  host.append(svg);
}
function saveActOption(input){
  const value=input.type==='checkbox'?input.checked:input.value;
  actMessage('Сохраняю…');
  return actAction({options:{[input.dataset.actOpt]:value}},false);
}
$$('[data-act-opt]:not(#actLog)').forEach(x=>x.onchange=()=>saveActOption(x));
$('#actSave').onclick=()=>saveActOption($('#actLog'));
$('#actPage').onchange=$('#actOnlyPoints').onchange=renderCampaign;
$('#actSpec').onchange=renderCampaignTree;
$('#actImport').onclick=async()=>{
  const button=$('#actImport'), input=$('#actBuildCode');
  if(!input.value.trim())return;
  button.disabled=true; actMessage('Загружаю билд…');
  try{await actAction({import:input.value},true);}finally{button.disabled=false;}
};
$('#actClearBuild').onclick=()=>actAction({import:''},true);
$('#actSaveAtlas').onclick=()=>actAction({atlasNotes:$('#actAtlasNotes').value},false);
$('#actUnpin').onclick=()=>actAction({pin:''},false);
setInterval(()=>{if(activeTab==='campaign'&&!actPending)loadCampaign(!actSettingsReady);},1500);

/* ── polling (left rail vitals/zone/census) ── */
async function getJSON(u){ const r=await fetch(u,{cache:'no-store'}); if(!r.ok) throw 0; return r.json(); }
function setConn(live){ $('#conn').classList.toggle('live',live); $('#connTxt').textContent = live?'live':'offline'; }

const invOpen=new Set();
let invSig='';
async function loadInventory(){
  const host=$('#invList'); if(!host) return;
  try{
    const d=await getJSON('/api/inventory');
    const bags=(d.bags||[]).slice().sort((a,b)=>a.id-b.id);
    const sig=bags.map(b=>b.id+':'+b.count).join(',');
    if(!bags.length){ invSig=''; host.innerHTML='<div class="row"><div class="rl hint-row">No occupied inventories. Enter a zone with items in the backpack.</div></div>'; return; }
    if(sig===invSig && host.querySelector('details')) return;
    invSig=sig;
    host.innerHTML=bags.map(b=>{
      const items=(b.items||[]).map(it=>{
        const stack=it.stack>1?' ×'+it.stack:'';
        const cell=(it.w>1||it.h>1)?` ${it.w}×${it.h}`:'';
        return '<div class="kv"><span>('+it.x+','+it.y+') '+esc(it.rarity)+cell+'</span><span>'+esc(it.name)+stack+(it.identified?'':' · unid')+'</span></div>';
      }).join('');
      const open=invOpen.has(b.id)?' open':'';
      return '<details class="bag" data-bag="'+b.id+'"'+open+'><summary><b>'+esc(b.label)+'</b><span>'+b.columns+'×'+b.rows+' · '+b.count+' items · id '+b.id+'</span></summary><div class="bagitems">'+items+'</div></details>';
    }).join('');
    host.querySelectorAll('details.bag').forEach(el=>{
      el.ontoggle=()=>{ const id=+el.dataset.bag; if(el.open) invOpen.add(id); else invOpen.delete(id); };
    });
  }catch(e){ host.innerHTML='<div class="row"><div class="rl hint-row">Inventory read failed.</div></div>'; }
}

let plugId='follower';
let plugBuilt='';
let plugTimer=0;
let rg=null;
const RGEX=[
 {mode:'press', key:'E', every:0.3, expr:'MonsterCount(10) >= 1 && (HasSkill("PlayerDefaultSpearThrow") || !HasBuff("WarBanner"))', text:'Если в радиусе 10 есть любой враг и на панели есть PlayerDefaultSpearThrow, либо нет баффа WarBanner — жмёт кнопку каждые 0,3 секунды. Интервал и есть кулдаун: чаще, чем раз в 0,3 с, кнопка не нажмётся.'},
 {mode:'press', key:'E', every:0.2, expr:'MonsterCount(100, "unique") >= 1', text:'Если в радиусе 100 один или больше уникальных врагов — жмёт E каждые 0,2 секунды.'},
 {mode:'press', key:'R', every:0.4, expr:'MonsterCount(40, "rare+") >= 1', text:'Если в радиусе 40 есть редкий или уникальный враг — жмёт R каждые 0,4 секунды.'},
 {mode:'press', key:'D', every:0.5, expr:'CorpseCount(35) >= 1 && HasSkill("DetonateDead")', text:'Если в радиусе 35 есть хотя бы один труп и на панели DetonateDead — жмёт D каждые 0,5 секунды. Так взрывают трупы.'},
 {mode:'press', key:'W', every:0.8, expr:'!HasBuff("WarBanner") && HasSkill("WarBanner")', text:'Если баффа WarBanner нет, а умение на панели есть — жмёт W каждые 0,8 секунды, то есть когда прошёл кулдаун правила.'},
 {mode:'press', key:'T', every:0.4, expr:'Hp < 50 && MonsterCount(30) >= 1', text:'Если жизнь ниже 50% и в радиусе 30 есть враг — жмёт T каждые 0,4 секунды.'},
 {mode:'press', key:'1', every:0.6, expr:'MonsterCount(45, "magic+") >= 3', text:'Если в радиусе 45 три или больше магических, редких или уникальных врагов — жмёт 1 каждые 0,6 секунды.'},
 {mode:'press', key:'F', every:1, expr:'HasAilment("Bleeding") || HasAilment("Poisoned")', text:'Если на персонаже кровотечение или яд — жмёт F раз в секунду, пока недуг не спадёт.'},
 {mode:'press', key:'Q', every:0.3, expr:'!HasBuff("grace_period") && MonsterCount(20) >= 1', text:'Если неуязвимость после входа уже кончилась и в радиусе 20 есть враг — жмёт Q каждые 0,3 секунды.'},
 {mode:'hold', key:'Q', every:0.3, expr:'MonsterCount(40) >= 1', text:'ЗАЖАТИЕ. Пока в радиусе 40 есть любой враг — кнопка удерживается, как Q у Only Move. Врагов не осталось — кнопка отпускается.'},
 {mode:'hold', key:'E', every:0.3, expr:'MonsterCount(25) >= 1 && HasSkill("PlayerDefaultSpearThrow")', text:'ЗАЖАТИЕ. Пока в радиусе 25 есть враг и на панели PlayerDefaultSpearThrow — E зажата. Условие пропало — E отпущена.'},
 {mode:'press', key:'2', every:0.5, expr:'CorpseCount(20) >= 3', text:'Если в радиусе 20 три или больше трупов — жмёт 2 каждые 0,5 секунды.'},
 {mode:'press', key:'3', every:0.4, expr:'Es < 40 && MonsterCount(30) >= 1', text:'Если энергетический щит ниже 40% и рядом враг — жмёт 3 каждые 0,4 секунды.'},
 {mode:'press', key:'4', every:0.35, expr:'MonsterCount(15, "unique") >= 1 && Hp > 30', text:'Если в радиусе 15 есть уникальный враг и жизнь ещё выше 30% — жмёт 4 каждые 0,35 секунды.'}
];
function rgId(){ return Math.random().toString(36).slice(2,10); }
function rgBlank(){ return {id:rgId(), enabled:true, mode:'press', key:'E', expr:'', minInterval:0.3, when:[], actions:[]}; }
async function loadPlugins(){
  const list=$('#plugList'), det=$('#plugDetail');
  if(!list||!det) return;
  try{
    const d=await getJSON('/api/plugins');
    const plugins=d.plugins||[];
    list.innerHTML=plugins.map(p=>'<button type="button" class="navrow'+(p.id===plugId?' sel':'')+'" data-plug="'+esc(p.id)+'"><span class="navname">'+esc(p.title)+'</span><span class="navtag">'+(p.enabled?'on':'off')+'</span></button>').join('');
    list.querySelectorAll('[data-plug]').forEach(b=>b.onclick=()=>{ if(plugId!==b.dataset.plug){ plugId=b.dataset.plug; plugBuilt=''; } loadPlugins(); });
    const p=plugins.find(x=>x.id===plugId)||plugins[0];
    if(!p){ det.innerHTML=''; return; }
    if(p.editor==='reagent'){
      if(plugBuilt!=='reagent' || !$('#rgRoot')){
        plugBuilt='reagent';
        rg=JSON.parse(JSON.stringify((p.panel&&p.panel.config)||{rules:[]}));
        if(!rg.rules) rg.rules=[];
        det.innerHTML='<h3>'+esc(p.title)+'</h3><div class="row"><div class="rl hint-row">'+esc(p.summary)+'</div></div>'
          +'<label class="drflag"><input type="checkbox" id="plugOn"'+(p.enabled?' checked':'')+'> Включён</label>'
          +'<div class="rgrow"><button type="button" class="chip" id="rgDump">Записать снимок в лог</button><span>Файл reagent-debug.log лежит рядом с программой. Кнопка зажимается только когда окно Path of Exile 2 впереди.</span></div>'
          +'<div id="rgLive"></div><div id="rgRoot"></div>';
        $('#plugOn').onchange=savePlugin;
        const dump=$('#rgDump'); if(dump) dump.onclick=rgDump;
        drawRoot();
      }
      paintLive(p.panel&&p.panel.live);
    } else if(p.editor==='signs' || p.id==='signs'){
      if(plugBuilt!=='signs' || !$('#sgRoot')){
        plugBuilt='signs';
        sg=JSON.parse(JSON.stringify(p.panel||{radius:'20',key:'Q',hotNear:'F2',hotList:'F3',entries:[{text:'Portal to',exact:false}],file:''}));
        if(!sg.entries) sg.entries=[];
        det.innerHTML='<div id="sgRoot"><h3>'+esc(p.title)+'</h3><div class="row"><div class="rl hint-row">'+esc(p.summary)+'</div></div>'
          +'<div class="controls"><button type="button" class="signbtn" id="sgOpen">Список</button></div>'
          +'<div class="signprev" id="sgPreview"></div>'
          +'<div class="signfile" id="sgFile"></div>'
          +'<label class="drflag"><input type="checkbox" id="plugOn"'+(p.enabled?' checked':'')+'> Включён</label>'
          +'<div class="row"><div class="rl">Дистанция клика (клетки, 0 = как только на экране)<input id="sgRadius" data-key="radius" value="'+esc(sg.radius||'20')+'"></div></div>'
          +'<div class="row"><div class="rl">Клавиша бега<input id="sgKey" data-key="key" value="'+esc(sg.key||'Q')+'"></div></div>'
          +'<div class="row"><div class="rl">Хоткей: ближайшая надпись<input id="sgNear" data-key="hotNear" value="'+esc(sg.hotNear||'F2')+'"></div></div>'
          +'<div class="row"><div class="rl">Хоткей: по списку<input id="sgList" data-key="hotList" value="'+esc(sg.hotList||'F3')+'"></div></div>'
          +'<div class="row"><div class="rl">Хоткей: только отмеченные<input id="sgPick" data-key="hotPick" value="'+esc(sg.hotPick||'F1')+'"></div></div>'
          +'<div class="kv" id="plugStatus"><span>Status</span><span id="sgStatus"></span></div></div>';
        $('#plugOn').onchange=savePlugin;
        det.querySelectorAll('input[data-key]').forEach(el=>el.oninput=savePlugin);
        $('#sgOpen').onclick=()=>{ sgSnap=JSON.parse(JSON.stringify(sg)); ensureSignPop(); drawSignRows(); $('#signPop').classList.add('open'); };
        signPreview();
      }
      const pop=$('#signPop');
      if(sg && p.panel && !sgCommit && (!pop || !pop.classList.contains('open'))){
        if(Array.isArray(p.panel.entries)) sg.entries=JSON.parse(JSON.stringify(p.panel.entries));
        if(p.panel.file) sg.file=p.panel.file;
        signPreview();
      }
      const sgSt=$('#sgStatus'); if(sgSt) sgSt.textContent=p.status||'';
      if($('#plugOn')) $('#plugOn').checked=p.enabled;
    } else if(p.editor==='loot' || p.id==='loot'){
      if(plugBuilt!=='loot' || !$('#lootRoot')){
        plugBuilt='loot';
        loot=JSON.parse(JSON.stringify(p.panel||{radius:'20',key:'Q',hot:'Z',auto:true,mode:'game',filter:'',folder:'',files:[],rules:[]}));
        if(!loot.rules) loot.rules=[];
        const files=(loot.files||[]).map(f=>'<option value="'+esc(f)+'"'+(loot.filter===f?' selected':'')+'>'+esc(f)+'</option>').join('');
        det.innerHTML='<div id="lootRoot"><h3>'+esc(p.title)+'</h3><div class="row"><div class="rl hint-row">'+esc(p.summary)+'</div></div>'
          +'<label class="drflag"><input type="checkbox" id="plugOn"'+(p.enabled?' checked':'')+'> Включён</label>'
          +'<label class="drflag"><input type="checkbox" id="lootAuto"'+(loot.auto?' checked':'')+'> Автоподбор в радиусе</label>'
          +'<div class="row"><div class="rl">Радиус (клетки, 0 = как только на экране)<input id="lootRadius" data-key="radius" value="'+esc(loot.radius||'20')+'"></div></div>'
          +'<div class="row"><div class="rl">Клавиша бега<input id="lootKey" data-key="key" value="'+esc(loot.key||'Q')+'"></div></div>'
          +'<div class="row"><div class="rl">Хоткей: собрать всё<input id="lootHot" data-key="hot" value="'+esc(loot.hot||'Z')+'"></div></div>'
          +'<div class="row"><div class="rl">Чем фильтровать<select id="lootMode" data-key="mode"><option value="game"'+(loot.mode==='game'?' selected':'')+'>Игровой — что видно на земле</option><option value="custom"'+(loot.mode==='custom'?' selected':'')+'>Кастомный список</option><option value="file"'+(loot.mode==='file'?' selected':'')+'>Файл .filter</option></select></div></div>'
          +'<div class="row" id="lootFileRow"><div class="rl">Файл<select id="lootFile" data-key="filter"><option value="">—</option>'+files+'</select></div></div>'
          +'<div class="controls"><button type="button" class="signbtn" id="lootOpen">Кастомный фильтр</button></div>'
          +'<div class="signfile" id="lootFolder"></div>'
          +'<div class="kv" id="plugStatus"><span>Status</span><span id="lootStatus"></span></div></div>';
        $('#plugOn').onchange=savePlugin;
        $('#lootAuto').onchange=savePlugin;
        det.querySelectorAll('input[data-key], select[data-key]').forEach(el=>{ el.oninput=savePlugin; el.onchange=savePlugin; });
        $('#lootMode').onchange=()=>{ lootMode(); savePlugin(); };
        $('#lootOpen').onclick=()=>{ lootSnap=JSON.parse(JSON.stringify(loot)); ensureLootPop(); drawLoot(); $('#lootPop').classList.add('open'); };
        lootMode();
      }
      const lf=$('#lootFolder'); if(lf && p.panel && p.panel.folder) lf.textContent='Папка фильтров: '+p.panel.folder;
      const lst=$('#lootStatus'); if(lst) lst.textContent=p.status||'';
      if($('#plugOn')) $('#plugOn').checked=p.enabled;
    } else if(p.id==='atlas'){
      if(plugBuilt!=='atlas' || !$('#atlasRoot')){
        plugBuilt='atlas';
        const fv=k=>{ const f=(p.fields||[]).find(x=>x.key===k); return f&&f.value!=null?String(f.value):''; };
        det.innerHTML='<div id="atlasRoot"><h3>'+esc(p.title)+'</h3><div class="row"><div class="rl hint-row">'+esc(p.summary)+'</div></div>'
          +'<label class="drflag"><input type="checkbox" id="plugOn"'+(p.enabled?' checked':'')+'> Включён</label>'
          +'<div class="row"><div class="rl">Хоткей центра<input id="atlasHot" data-key="hotkey" value="'+esc(fv('hotkey')||'H')+'"></div></div>'
          +'<div class="row"><div class="rl">Хоткей перехода<input id="atlasGo" data-key="go" value="'+esc(fv('go')||'F2')+'"></div></div>'
          +'<div class="row"><div class="rl">Радиус клика, px<small>левый клик только когда узел ближе этого к центру экрана</small><input id="atlasRadius" data-key="radius" value="'+esc(fv('radius')||'200')+'"></div></div>'
          +'<div class="row"><div class="rl">Радиус перетаскивания, px<small>зажатая ЛКМ ходит внутри этого круга от центра</small><input id="atlasDrag" data-key="drag" value="'+esc(fv('drag')||'400')+'"></div></div>'
          +'<div class="row"><div class="rl">Цели<small>виды, метки, контент и имена карт с вкладки Atlas</small></div></div>'
          +'<div id="atlasPicks" style="display:flex;flex-wrap:wrap;gap:6px;margin:0 0 8px"></div>'
          +'<div class="signadd"><select id="atlasPick"><option value="">Загрузка списка…</option></select>'
          +'<button type="button" class="chip" id="atlasAdd">Добавить</button>'
          +'<button type="button" class="chip" id="atlasReload">Обновить список</button></div>'
          +'<div class="hint-row" id="atlasCatNote"></div>'
          +'<input id="atlasTargets" data-key="targets" type="hidden" value="'+esc(fv('targets')||'Unique')+'">'
          +'<details class="bag"><summary>Камни</summary><div class="body">'
          +'<label class="drflag"><input type="checkbox" id="atlasStones"'+(fv('stones')==='0'?'':' checked')+'> Вставлять Waystone и жать Traverse</label>'
          +'<label class="drflag"><input type="checkbox" id="atlasTablets"'+(fv('tablets')==='0'?'':' checked')+'> Вставлять таблички, если они есть в рюкзаке</label>'
          +'<div class="row"><div class="rl hint-row">После клика по узлу берёт любой Waystone из рюкзака 12×5, вставляет его Ctrl+кликом и жмёт Traverse. Таблички — до четырёх, и только пока этот переключатель включён. Если их нет, запуск всё равно идёт. Затем кликает портал, надпись которого совпадает с именем узла.</div></div>'
          +'</div></details>'
          +'<div class="kv" id="plugStatus"><span>Status</span><span id="atlasStatus"></span></div></div>';
        $('#plugOn').onchange=savePlugin;
        det.querySelectorAll('input[data-key]').forEach(el=>{ if(el.type==='hidden') return; el.oninput=savePlugin; });
        $('#atlasStones').onchange=savePlugin;
        $('#atlasTablets').onchange=savePlugin;
        $('#atlasAdd').onclick=atlasAdd;
        $('#atlasReload').onclick=()=>{ atlasCat=null; atlasFill(); };
        atlasPaint();
        atlasFill();
      }
      const ast=$('#atlasStatus'); if(ast) ast.textContent=p.status||'';
      if($('#plugOn') && document.activeElement!==$('#plugOn')) $('#plugOn').checked=p.enabled;
    } else {
      const typing=det.contains(document.activeElement);
      if(plugBuilt!==p.id || !typing){
        plugBuilt=p.id;
        det.innerHTML='<h3>'+esc(p.title)+'</h3><div class="row"><div class="rl hint-row">'+esc(p.summary)+'</div></div>'
          +'<label class="drflag"><input type="checkbox" id="plugOn"'+(p.enabled?' checked':'')+'> Enabled</label>'
          +(p.id==='radar'?'<button type="button" class="addbtn" id="openMarks2">Редактор Landmarks</button>':'')
          +p.fields.map(f=>'<div class="row"><div class="rl">'+esc(f.label)+plugField(f)+'</div></div>').join('')
          +'<div class="kv" id="plugStatus"><span>Status</span><span></span></div>';
        $('#plugOn').onchange=savePlugin;
        const marksBtn=$('#openMarks2'); if(marksBtn) marksBtn.onclick=openMapEditor;
        det.querySelectorAll('input[data-key]').forEach(el=>{ el.oninput=savePlugin; el.onchange=savePlugin; });
        det.querySelectorAll('select[data-key]').forEach(el=>el.onchange=savePlugin);
      } else if($('#plugOn')) $('#plugOn').checked=p.enabled;
      p.fields.forEach(f=>{
        if(f.type!=='readonly') return;
        const el=det.querySelector('input[data-ro="'+f.key+'"]');
        if(el && el.value!==(f.value||'')) el.value=f.value||'';
      });
      const st=det.querySelector('#plugStatus span:last-child');
      if(st) st.textContent=p.status||'';
    }
    list.querySelectorAll('[data-plug]').forEach(b=>{
      const row=plugins.find(x=>x.id===b.dataset.plug);
      const tag=b.querySelector('.navtag');
      if(row&&tag) tag.textContent=row.enabled?'on':'off';
    });
  }catch(e){ det.innerHTML='<div class="row"><div class="rl hint-row">Plugins are unavailable.</div></div>'; }
}
function paintLive(live){
  const el=$('#rgLive'); if(!el||!live) return;
  const chips=(live.buffs||[]).map(b=>'<span class="rgchip">'+esc(b)+'</span>').join('') || '<span class="rgchip">бафов пока нет</span>';
  const skills=(live.skills||[]).map(s=>'<button type="button" class="rgchip" data-skill="'+esc(s)+'">'+esc(s)+'</button>').join('') || '<span class="rgchip">скиллы ещё не прочитаны</span>';
  el.innerHTML='<div class="rgbox"><div class="kv"><span>Сейчас</span><span>'+esc(live.status||'')+'</span></div>'
    +'<div class="kv"><span>Жизнь</span><span>'+Math.round(live.hp||0)+'% · мана '+Math.round(live.mana||0)+'% · щит '+Math.round(live.es||0)+'%</span></div>'
    +'<div class="kv"><span>Рядом</span><span>'+(live.monsters||0)+' врагов · '+(live.corpses||0)+' трупов</span></div>'
    +'<div class="row"><div class="rl">Бафы</div><div class="rgchips">'+chips+'</div></div>'
    +'<div class="row"><div class="rl">Скиллы <small>клик копирует имя в буфер</small></div><div class="rgchips">'+skills+'</div></div>'
    +(live.note&&live.note!=='ok'?'<div class="row"><div class="rl hint-row">'+esc(live.note)+'</div></div>':'')+'</div>';
  el.querySelectorAll('[data-skill]').forEach(b=>b.onclick=()=>navigator.clipboard.writeText(b.dataset.skill));
  (live.rules||[]).forEach(r=>{
    const h=document.querySelector('[data-hot="'+r.id+'"]');
    if(!h) return;
    h.textContent=r.error || (r.hot?'условие верно':'ждёт');
    h.classList.toggle('rgon', !!r.hot && !r.error);
  });
}
function drawRoot(){
  const root=$('#rgRoot'); if(!root||!rg) return;
  const rules=rg.rules||[];
  let html='<div class="rgbox"><div class="rgrow"><span>Не считать дальше</span><input class="numin" id="rgRange" type="number" min="10" max="500" value="'+(rg.maxRange??200)+'"><span>клеток</span>'
    +'<label><input type="checkbox" id="rgGrace"'+(rg.ignoreGrace?' checked':'')+'> Жать и во время неуязвимости после входа</label></div>'
    +'<div class="row"><div class="rl hint-row">У каждого правила одна кнопка и одна строка. Нажатие — короткое нажатие раз в N секунд, пока строка истинна. Зажатие — держит кнопку всё время, пока строка истинна, и отпускает, когда она стала ложной.</div></div></div>';
  rules.forEach((r,i)=>{
    const hold=r.mode==='hold';
    html+='<div class="rgbox"><div class="rgrow"><label><input type="checkbox" data-on="'+i+'"'+(r.enabled?' checked':'')+'> Правило</label>'
      +'<span class="rghot" data-hot="'+esc(r.id)+'">ждёт</span>'
      +'<select data-mode="'+i+'"><option value="press"'+(hold?'':' selected')+'>Нажатие</option><option value="hold"'+(hold?' selected':'')+'>Зажатие</option></select>'
      +'<span>Кнопка</span><input type="text" data-key="'+i+'" value="'+esc(r.key||'E')+'" placeholder="E, Q, F2, LMB">'
      +(hold?'':'<span>каждые</span><input class="numin" type="number" step="0.05" min="0.05" data-every="'+i+'" value="'+(r.minInterval??0.3)+'"><span>с</span>')
      +'<button type="button" class="chip" data-del="'+i+'">Удалить</button></div>'
      +'<textarea class="rgexpr" data-expr="'+i+'">'+esc(r.expr||'')+'</textarea></div>';
  });
  html+='<button type="button" class="addbtn" id="rgAdd">Добавить правило</button>';
  html+='<div class="rgbox"><h3 style="margin:0 0 8px">Готовые условия</h3><div class="row"><div class="rl hint-row">Скопируйте строку и вставьте её в поле правила. «Подставить» записывает строку, кнопку и режим в новое правило.</div></div>';
  RGEX.forEach((ex,i)=>{
    html+='<div class="rgbox"><div class="row"><div class="rl">'+esc(ex.text)+'</div></div>'
      +'<textarea class="rgexpr" readonly>'+esc(ex.expr)+'</textarea>'
      +'<div class="rgrow"><button type="button" class="chip" data-copy="'+i+'">Копировать</button>'
      +'<button type="button" class="chip" data-use="'+i+'">Подставить</button></div></div>';
  });
  html+='</div>';
  root.innerHTML=html;
  const rr=$('#rgRange'), gr=$('#rgGrace');
  if(rr) rr.onchange=()=>{ rg.maxRange=+rr.value||200; savePlugin(); };
  if(gr) gr.onchange=()=>{ rg.ignoreGrace=gr.checked; savePlugin(); };
  const add=$('#rgAdd'); if(add) add.onclick=()=>{ rg.rules.push(rgBlank()); drawRoot(); savePlugin(); };
  root.querySelectorAll('[data-on]').forEach(el=>el.onchange=()=>{ rg.rules[+el.dataset.on].enabled=el.checked; savePlugin(); });
  root.querySelectorAll('[data-mode]').forEach(el=>el.onchange=()=>{ rg.rules[+el.dataset.mode].mode=el.value; drawRoot(); savePlugin(); });
  root.querySelectorAll('[data-key]').forEach(el=>el.oninput=()=>{ rg.rules[+el.dataset.key].key=el.value; savePlugin(); });
  root.querySelectorAll('[data-every]').forEach(el=>el.oninput=()=>{ rg.rules[+el.dataset.every].minInterval=+el.value||0.3; savePlugin(); });
  root.querySelectorAll('[data-expr]').forEach(el=>el.oninput=()=>{ rg.rules[+el.dataset.expr].expr=el.value; savePlugin(); });
  root.querySelectorAll('[data-del]').forEach(el=>el.onclick=()=>{ rg.rules.splice(+el.dataset.del,1); if(!rg.rules.length) rg.rules.push(rgBlank()); drawRoot(); savePlugin(); });
  root.querySelectorAll('[data-copy]').forEach(el=>el.onclick=()=>{ const ex=RGEX[+el.dataset.copy]; navigator.clipboard.writeText(ex.expr); el.textContent='Скопировано'; });
  root.querySelectorAll('[data-use]').forEach(el=>el.onclick=()=>{
    const src=RGEX[+el.dataset.use];
    rg.rules.push({id:rgId(), enabled:true, mode:src.mode, key:src.key, expr:src.expr, minInterval:src.every, when:[], actions:[]});
    drawRoot(); savePlugin();
  });
}
let atlasCat=null;
function atlasTokens(s){ return (s||'').split(/[,;]/).map(t=>t.trim()).filter(Boolean); }
function atlasPaint(){
  const box=$('#atlasPicks'), hid=$('#atlasTargets');
  if(!box||!hid) return;
  const tokens=atlasTokens(hid.value);
  box.innerHTML=tokens.length
    ? tokens.map((t,i)=>'<button type="button" class="chip" data-atdel="'+i+'">'+esc(t)+' ×</button>').join('')
    : '<span class="hint-row">Целей нет — выбери пункт и нажми «Добавить».</span>';
  box.querySelectorAll('[data-atdel]').forEach(b=>b.onclick=()=>{
    const list=atlasTokens($('#atlasTargets').value);
    list.splice(+b.dataset.atdel,1);
    $('#atlasTargets').value=list.join(', ');
    atlasPaint();
    savePlugin();
  });
}
function atlasAdd(){
  const sel=$('#atlasPick'), hid=$('#atlasTargets');
  if(!sel||!hid) return;
  const v=(sel.value||'').trim();
  if(!v) return;
  const list=atlasTokens(hid.value);
  if(list.some(t=>t.toLowerCase()===v.toLowerCase())) return;
  list.push(v);
  hid.value=list.join(', ');
  atlasPaint();
  savePlugin();
}
async function atlasFill(){
  const sel=$('#atlasPick'); if(!sel) return;
  let d=atlasCat;
  if(!d){ try{ d=await getJSON('/api/atlas'); atlasCat=d; }catch(e){ d=null; } }
  const take=a=>(a||[]).map(x=>x&&x.tag).filter(Boolean);
  const groups=[
    ['Виды', take(d&&d.allKinds)],
    ['Метки', take(d&&d.allDataTags)],
    ['Контент', take(d&&d.allTags)],
    ['Карты', take(d&&d.allMaps)]
  ];
  if(!groups[0][1].length) groups[0][1]=['Unique','Citadel','Boss','Tower','Merchant'];
  const seen={};
  let html='<option value="">Выбери цель</option>';
  groups.forEach(g=>{
    const opts=[];
    g[1].forEach(tag=>{
      const t=String(tag).trim(); if(!t) return;
      const k=t.toLowerCase(); if(seen[k]) return; seen[k]=1;
      opts.push('<option value="'+esc(t)+'">'+esc(t)+'</option>');
    });
    if(opts.length) html+='<optgroup label="'+esc(g[0])+'">'+opts.join('')+'</optgroup>';
  });
  sel.innerHTML=html;
  const note=$('#atlasCatNote');
  if(note) note.textContent=(d&&d.nodes&&d.nodes.total)
    ? ('Список с атласа: '+d.nodes.total+' узлов. Можно выбрать несколько целей.')
    : 'Открой атлас в игре и нажми «Обновить список», чтобы появились имена карт и контент.';
}
function plugField(f){
  if(f.type==='readonly') return '<input data-ro="'+esc(f.key)+'" value="'+esc(f.value)+'" readonly>';
  if(f.type==='check') return '<label class="drflag"><input type="checkbox" data-key="'+esc(f.key)+'"'+(f.value==='1'?' checked':'')+'></label>';
  if(f.type==='select'){
    const opts=(f.options||'').split('|').filter(Boolean).map(o=>{
      const i=o.indexOf('=');
      const v=i<0?o:o.slice(0,i);
      const l=i<0?o:o.slice(i+1);
      return '<option value="'+esc(v)+'"'+(String(f.value)===v?' selected':'')+'>'+esc(l)+'</option>';
    }).join('');
    return '<select data-key="'+esc(f.key)+'">'+opts+'</select>';
  }
  return '<input data-key="'+esc(f.key)+'" value="'+esc(f.value)+'">';
}
let sg=null, sgSnap=null, sgCommit=false;
let loot=null, lootSnap=null, lootCommit=false;
const LOOT_KINDS=[['currency','Валюта'],['unique','Уникальные'],['base','Базы'],['other','Прочее']];
function ensureSignPop(){
  if($('#signPop')) return;
  const pop=document.createElement('div');
  pop.id='signPop';
  pop.innerHTML='<div class="pickbox"><div class="pickhead"><b style="color:var(--gold-bright);font-family:Cinzel,Georgia,serif">Список надписей</b></div>'
    +'<div class="picklist" id="signRows"></div>'
    +'<div class="signadd"><input id="signText" placeholder="Portal to или полное имя"><select id="signKind"><option value="exact" selected>Точное название</option><option value="part">Частичное</option></select><label class="drflag" style="flex:none"><input type="checkbox" id="signHot"> В хоткей</label><button type="button" class="chip" id="signAdd">Добавить</button></div>'
    +'<div class="signfoot"><button type="button" class="chip" id="signSave">Сохранить</button><button type="button" class="pickclose" id="signClose">Закрыть</button></div></div>';
  document.body.appendChild(pop);
  pop.onclick=e=>{ if(e.target===pop){ if(sgSnap) sg=sgSnap; pop.classList.remove('open'); signPreview(); } };
  pop.querySelector('#signText').onkeydown=e=>{ if(e.key==='Enter'){ e.preventDefault(); pop.querySelector('#signAdd').click(); } };
  pop.querySelector('#signAdd').onclick=()=>{
    const text=$('#signText').value.trim(); if(!text||!sg) return;
    sg.entries.push({text:text, exact:$('#signKind').value==='exact', hot:!!($('#signHot')&&$('#signHot').checked)});
    $('#signText').value=''; drawSignRows();
  };
  pop.querySelector('#signSave').onclick=()=>{ sgSnap=JSON.parse(JSON.stringify(sg)); pop.classList.remove('open'); sgCommit=true; signPreview(); savePlugin(); };
  pop.querySelector('#signClose').onclick=()=>{ if(sgSnap) sg=sgSnap; pop.classList.remove('open'); signPreview(); };
}
function signPreview(){
  const prev=$('#sgPreview'); if(!prev||!sg) return;
  const rows=sg.entries||[];
  prev.textContent=rows.length?rows.map(e=>(e.hot?'★ ':'')+e.text+(e.exact?' · точное':' · часть')).join('   ·   '):'Список пуст. Нажмите «Список», добавьте фразу и нажмите Сохранить.';
  const f=$('#sgFile'); if(f) f.textContent=sg.file?('Файл: '+sg.file):'';
}
function lootMode(){ const m=$('#lootMode'), row=$('#lootFileRow'); if(row) row.style.display=m&&m.value==='file'?'':'none'; }
function ensureLootPop(){
  if($('#lootPop')) return;
  const pop=document.createElement('div'); pop.id='lootPop';
  const secs=LOOT_KINDS.map(([k,t])=>'<details class="lootsec"'+(k==='currency'?' open':'')+'><summary>'+t+'</summary><div class="body"><div id="loot-'+k+'"></div><div class="signadd"><input id="lootAdd-'+k+'" placeholder="Chaos Orb или Art/2DItems/..."><select id="lootMatch-'+k+'"><option value="name">Имя</option><option value="base">База</option><option value="art">Иконка</option></select><button type="button" class="chip" data-lootadd="'+k+'">Добавить</button></div></div></details>').join('');
  pop.innerHTML='<div class="pickbox"><div class="pickhead"><b style="color:var(--gold-bright);font-family:Cinzel,Georgia,serif">Кастомный фильтр</b></div><div class="picklist" id="lootSecs">'+secs+'</div><div class="signfoot"><button type="button" class="chip" id="lootSave">Сохранить</button><button type="button" class="pickclose" id="lootClose">Закрыть</button></div></div>';
  document.body.appendChild(pop);
  pop.onclick=e=>{ if(e.target===pop){ if(lootSnap) loot=lootSnap; pop.classList.remove('open'); } };
  pop.querySelector('#lootSave').onclick=()=>{ lootSnap=JSON.parse(JSON.stringify(loot)); pop.classList.remove('open'); lootCommit=true; savePlugin(); };
  pop.querySelector('#lootClose').onclick=()=>{ if(lootSnap) loot=lootSnap; pop.classList.remove('open'); };
  pop.querySelectorAll('[data-lootadd]').forEach(b=>b.onclick=()=>{
    const k=b.dataset.lootadd; const text=$('#lootAdd-'+k).value.trim(); if(!text||!loot) return;
    loot.rules.push({kind:k, text:text, match:$('#lootMatch-'+k).value});
    $('#lootAdd-'+k).value=''; drawLoot();
  });
}
function drawLoot(){
  if(!loot) return;
  LOOT_KINDS.forEach(([k])=>{
    const box=$('#loot-'+k); if(!box) return;
    const rows=loot.rules.map((r,i)=>({r,i})).filter(x=>x.r.kind===k);
    box.innerHTML=rows.length?rows.map(({r,i})=>'<div class="pickrow"><input data-lt="'+i+'" value="'+esc(r.text)+'" style="flex:1;min-width:0;font:inherit;color:var(--ink);background:#0c0a07;border:1px solid var(--line);border-radius:3px;padding:6px 8px"><select data-lm="'+i+'"><option value="name"'+(r.match==='name'?' selected':'')+'>Имя</option><option value="base"'+(r.match==='base'?' selected':'')+'>База</option><option value="art"'+(r.match==='art'?' selected':'')+'>Иконка</option></select><button type="button" class="delbtn" data-ldel="'+i+'">Удалить</button></div>').join(''):'<div class="pickempty">Пусто</div>';
    box.querySelectorAll('[data-lt]').forEach(el=>el.oninput=()=>{ loot.rules[+el.dataset.lt].text=el.value; });
    box.querySelectorAll('[data-lm]').forEach(el=>el.onchange=()=>{ loot.rules[+el.dataset.lm].match=el.value; });
    box.querySelectorAll('[data-ldel]').forEach(b=>b.onclick=()=>{ loot.rules.splice(+b.dataset.ldel,1); drawLoot(); });
  });
}
function drawSignRows(){
  const box=$('#signRows'); if(!box||!sg) return;
  const rows=sg.entries||[];
  box.innerHTML=rows.length?rows.map((e,i)=>'<div class="pickrow"><input data-sgtext="'+i+'" value="'+esc(e.text)+'" style="flex:1;min-width:0;font:inherit;color:var(--ink);background:#0c0a07;border:1px solid var(--line);border-radius:3px;padding:6px 8px"><select data-sgexact="'+i+'"><option value="exact"'+(e.exact?' selected':'')+'>Точное</option><option value="part"'+(!e.exact?' selected':'')+'>Частичное</option></select><label class="drflag" style="flex:none"><input type="checkbox" data-sghot="'+i+'"'+(e.hot?' checked':'')+'> Хоткей</label><button type="button" class="delbtn" data-sgdel="'+i+'">Удалить</button></div>').join(''):'<div class="pickempty">Список пуст. Добавьте фразу ниже — её можно потом отредактировать.</div>';
  box.querySelectorAll('[data-sgtext]').forEach(el=>el.oninput=()=>{ sg.entries[+el.dataset.sgtext].text=el.value; });
  box.querySelectorAll('[data-sgexact]').forEach(el=>el.onchange=()=>{ sg.entries[+el.dataset.sgexact].exact=el.value==='exact'; });
  box.querySelectorAll('[data-sghot]').forEach(el=>el.onchange=()=>{ sg.entries[+el.dataset.sghot].hot=el.checked; });
  box.querySelectorAll('[data-sgdel]').forEach(b=>b.onclick=()=>{ sg.entries.splice(+b.dataset.sgdel,1); drawSignRows(); });
}
function rgDump(){
  const btn=$('#rgDump'); if(btn) btn.textContent='Пишу…';
  const on=$('#plugOn');
  const body={id:'reagent', enabled:!!(on&&on.checked), fields:{}, debug:true};
  if(rg) body.panel={config:rg};
  fetch('/api/plugins',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(body)})
    .then(()=>{ if(btn) btn.textContent='Записано'; })
    .catch(()=>{ if(btn) btn.textContent='Не записалось'; });
}
function savePlugin(){
  clearTimeout(plugTimer);
  plugTimer=setTimeout(async()=>{
    const fields={};
    document.querySelectorAll('#plugDetail input[data-key], #plugDetail select[data-key]').forEach(el=>{ if(el.closest('#rgRoot')) return; fields[el.dataset.key]=el.type==='checkbox'?(el.checked?'1':'0'):el.value; });
    const on=$('#plugOn');
    const body={id:plugId,enabled:!!(on&&on.checked),fields};
    if(plugId==='reagent' && rg) body.panel={config:rg};
    if(plugId==='loot'){
      const a=$('#lootAuto'); if(a) fields.auto=a.checked?'1':'0';
      if(loot && lootCommit){
        lootCommit=false;
        const rv=$('#lootRadius'), kv=$('#lootKey'), hv=$('#lootHot'), mv=$('#lootMode'), fv=$('#lootFile');
        if(rv) loot.radius=rv.value; if(kv) loot.key=kv.value; if(hv) loot.hot=hv.value;
        if(mv) loot.mode=mv.value; if(fv) loot.filter=fv.value;
        loot.auto=!!(a&&a.checked);
        body.panel=loot;
      }
    }
    if(plugId==='atlas'){
      const st=$('#atlasStones'); if(st) fields.stones=st.checked?'1':'0';
      const tb=$('#atlasTablets'); if(tb) fields.tablets=tb.checked?'1':'0';
    }
    if(plugId==='signs' && sg && sgCommit){
      sgCommit=false;
      const rv=$('#sgRadius'), kv=$('#sgKey'), nv=$('#sgNear'), lv=$('#sgList');
      if(rv) sg.radius=rv.value; if(kv) sg.key=kv.value; if(nv) sg.hotNear=nv.value; if(lv) sg.hotList=lv.value;
      body.panel=sg;
    }
    await fetch('/api/plugins',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(body)});
  },200);
}

async function tick(){
  try{
    state = await getJSON('/state');
    setConn(true);
    try{ zone = await getJSON('/api/zone'); }catch(e){ zone=null; }
    renderState();
    if(activeTab==='value') pollPrices();   // keep the league/status live (prices load a few s after launch)
    if(activeTab==='inventory') loadInventory();
    if(activeTab==='plugins') loadPlugins();
    pollAuto();
  }catch(e){ setConn(false); }
}

let autoBuilt=false;
let autoOn=false;
let autoBound=false;
function runPick(){
  const sel=$('#autoMode');
  return sel&&sel.value==='autofollow'?'autofollow':'automap';
}
function pollAuto(){
  getJSON('/api/plugins').then(d=>{
    const plugs=d.plugins||[];
    const sel=$('#autoMode');
    if(sel&&!sel.dataset.ready){
      sel.dataset.ready='1';
      const saved=localStorage.getItem('poe2run');
      if(saved==='autofollow'||saved==='automap') sel.value=saved;
      sel.onchange=()=>{ localStorage.setItem('poe2run', sel.value); pollAuto(); };
    }
    const follow=runPick()==='autofollow';
    const plug=plugs.find(p=>p.id===runPick());
    const line=plug&&plug.status?plug.status:'—';
    autoOn=!!(plug&&plug.enabled);
    const side=$('#autoSide'); if(side) side.textContent=line;
    const go=$('#autoGo'); if(go) go.textContent=autoOn?'Стоп':'Старт';
    const skipBtn=$('#autoSkip'); if(skipBtn) skipBtn.style.display=follow?'none':'';
    const edBtn=$('#openMarks'); if(edBtn) edBtn.style.display=follow?'none':'';
    const a=plugs.find(p=>p.id==='automap');
    const st=$('#autoStatus'); if(st&&a) st.textContent=a.status||'—';
    const stepField=a&&(a.fields||[]).find(f=>f.key==='step');
    const step=stepField?Math.max(0, parseInt(stepField.value,10)-1):0;
    $$('#autoSteps li').forEach((li,i)=>{ li.style.color=i===step?'var(--gold-bright)':''; li.style.fontWeight=i===step?'700':''; });
    if(!autoBound){
      autoBound=true;
      const btn=$('#autoGo'); if(btn) btn.onclick=()=>fetch('/api/plugins',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({id:runPick(),enabled:!autoOn})}).catch(()=>{});
      const skip=$('#autoSkip'); if(skip) skip.onclick=()=>fetch('/api/plugins',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({id:'automap',action:'skip'})}).catch(()=>{});
      const ed=$('#openMarks'); if(ed) ed.onclick=openMapEditor;
      const close=$('#markClose'); if(close) close.onclick=closeMapEditor;
      const add=$('#markAdd'); if(add) add.onclick=addMark;
      const cv=$('#markMap'); if(cv) cv.onclick=markClick;
    }
    paintParty(d.party, plugs);
    if(autoBuilt||activeTab!=='automap'){ if(activeTab==='automap') paintBoss(); return; }
    const host=$('#autoFields'); if(!host) return;
    const blocks=[['automap','AutoMap'],['boss','BossFight'],['exit','ExitMap']];
    host.innerHTML=blocks.map(([id,title])=>{
      const p=plugs.find(x=>x.id===id); if(!p) return '';
      const rows=(p.fields||[]).filter(f=>f.type!=='readonly').map(f=>{
        if(id==='automap'&&f.key==='boss') return '<div class="kv"><span>'+esc(f.label)+'</span><div id="bossPick"></div></div><input type="hidden" data-plug="automap" data-key="boss" value="'+esc(f.value)+'">';
        return '<div class="kv"><span>'+esc(f.label)+'</span><input data-plug="'+id+'" data-key="'+esc(f.key)+'" value="'+esc(f.value)+'" style="width:140px"></div>';
      }).join('');
      return '<div class="sect" style="margin-top:14px">'+title+'</div>'+rows;
    }).join('');
    host.querySelectorAll('input').forEach(el=>{ el.onchange=()=>postAuto(el.dataset.plug); });
    autoBuilt=true;
    paintBoss();
  }).catch(()=>{});
}
let markTimer=0, markData=null, markHit=null, bossSig='';
function openMapEditor(){
  const pop=$('#markPop'); if(!pop) return;
  pop.style.display='block';
  refreshMap();
  if(markTimer) clearInterval(markTimer);
  markTimer=setInterval(refreshMap, 1000);
}
function closeMapEditor(){
  const pop=$('#markPop'); if(pop) pop.style.display='none';
  if(markTimer){ clearInterval(markTimer); markTimer=0; }
}
async function refreshMap(){
  const pop=$('#markPop'); if(!pop || pop.style.display==='none') return;
  try{ markData=await getJSON('/api/map'); drawMap(); paintMarkLists(); }catch(e){}
}
function drawMap(){
  const canvas=$('#markMap'); if(!canvas||!markData||!markData.pw) return;
  const rect=canvas.getBoundingClientRect();
  const dpr=window.devicePixelRatio||1;
  canvas.width=Math.max(1, Math.floor(rect.width*dpr));
  canvas.height=Math.max(1, Math.floor(rect.height*dpr));
  const ctx=canvas.getContext('2d');
  ctx.setTransform(dpr,0,0,dpr,0,0);
  const w=rect.width, h=rect.height;
  const scale=Math.min(w/markData.pw, h/markData.ph);
  const ox=(w-markData.pw*scale)/2, oy=(h-markData.ph*scale)/2;
  canvas._fit={scale:scale, ox:ox, oy:oy, step:markData.step||1};
  ctx.fillStyle='#0c0a07'; ctx.fillRect(0,0,w,h);
  let raw=''; try{ raw=atob(markData.bits||''); }catch(e){ raw=''; }
  const off=document.createElement('canvas');
  off.width=markData.pw; off.height=markData.ph;
  const img=off.getContext('2d').createImageData(markData.pw, markData.ph);
  for(let i=0;i<raw.length && i*4+3<img.data.length;i++){
    const on=raw.charCodeAt(i)&1, o=i*4;
    img.data[o]=on?92:16; img.data[o+1]=on?104:12; img.data[o+2]=on?64:8; img.data[o+3]=255;
  }
  off.getContext('2d').putImageData(img,0,0);
  ctx.imageSmoothingEnabled=false;
  ctx.drawImage(off, ox, oy, markData.pw*scale, markData.ph*scale);
  const to=(x,y)=>[ox+(x/(markData.step||1))*scale, oy+(y/(markData.step||1))*scale];
  (markData.marks||[]).forEach(m=>{
    if(String(m.path||'').indexOf('point/')===0) return;
    const p=to(m.x,m.y);
    ctx.fillStyle='#7ec8ff'; ctx.beginPath(); ctx.arc(p[0],p[1],4,0,6.28); ctx.fill();
  });
  (markData.points||[]).filter(p=>p.area===markData.area).forEach(pt=>{
    const p=to(pt.x,pt.y);
    ctx.fillStyle='#e0a050'; ctx.fillRect(p[0]-3,p[1]-3,6,6);
  });
  const pl=to(markData.playerX||0, markData.playerY||0);
  ctx.strokeStyle='#f0d78c'; ctx.lineWidth=2;
  ctx.beginPath(); ctx.arc(pl[0],pl[1],6,0,6.28); ctx.stroke();
  const title=$('#markTitle'); if(title) title.textContent=(markData.title||markData.area||'нет карты')+' · '+markData.gridW+'×'+markData.gridH;
}
function markClick(ev){
  const canvas=$('#markMap'); if(!canvas||!canvas._fit||!markData) return;
  const r=canvas.getBoundingClientRect(), fit=canvas._fit;
  const gx=Math.round((ev.clientX-r.left-fit.ox)/fit.scale*fit.step);
  const gy=Math.round((ev.clientY-r.top-fit.oy)/fit.scale*fit.step);
  let best=null, bd=30*30;
  (markData.marks||[]).forEach(m=>{
    if(String(m.path||'').indexOf('point/')===0) return;
    const dx=m.x-gx, dy=m.y-gy, d=dx*dx+dy*dy;
    if(d<bd){ bd=d; best=m; }
  });
  markHit=best?{kind:'tile', path:best.path, name:best.name, x:Math.round(best.x), y:Math.round(best.y)}:{kind:'point', x:gx, y:gy};
  const hint=$('#markHint');
  if(hint) hint.textContent=best?('Тайл «'+(best.name||'')+'»'):('Точка '+gx+', '+gy);
  const box=$('#markName'); if(box && best && !box.value) box.value=best.name||'';
}
async function addMark(){
  if(!markData||!markHit){ const hint=$('#markHint'); if(hint) hint.textContent='Сначала кликни по карте'; return; }
  const name=(($('#markName')||{}).value||'').trim();
  if(!name) return;
  const all=!!document.querySelector('input[name="markScope"][value="all"]:checked');
  if(markHit.kind==='tile' && markHit.path){
    await fetch('/api/landmarks',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({set:{area:all?'*':(markData.area||'*'), pattern:markHit.path, label:name}})});
  }else{
    await fetch('/api/points',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({op:'add', area:markData.area, name:name, x:markHit.x, y:markHit.y, global:all})});
  }
  bossSig='';
  refreshMap();
  paintBoss();
}
function paintMarkLists(){
  const here=$('#markHere'), all=$('#markAll'); if(!here||!all||!markData) return;
  const area=markData.area||'';
  const pts=(markData.points||[]).filter(p=>p.area===area);
  here.innerHTML=pts.length?pts.map(p=>'<div class="kv"><span>'+esc(p.name)+' · '+p.x+','+p.y+(p.global?' · общее':'')+'</span><button type="button" data-area="'+esc(p.area)+'" data-name="'+esc(p.name)+'" data-x="'+p.x+'" data-y="'+p.y+'">×</button></div>').join(''):'<div class="hint-row">Точек на этой карте нет</div>';
  const names={};
  (markData.points||[]).forEach(p=>{ if(p.global && p.name) names[p.name]=1; });
  (markData.names||[]).forEach(n=>{ if(n) names[n]=1; });
  const keys=Object.keys(names).sort();
  all.innerHTML=keys.length?keys.map(n=>'<div class="kv"><span>'+esc(n)+'</span></div>').join(''):'<div class="hint-row">Общих имён нет</div>';
  here.querySelectorAll('button').forEach(b=>b.onclick=async()=>{
    await fetch('/api/points',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({op:'delete', area:b.dataset.area, name:b.dataset.name, x:+b.dataset.x, y:+b.dataset.y})});
    bossSig=''; refreshMap(); paintBoss();
  });
}
async function paintBoss(){
  const host=$('#bossPick');
  const hidden=document.querySelector('#autoFields input[data-key="boss"]');
  if(!host||!hidden) return;
  const set={};
  try{
    const d=await getJSON('/api/points');
    const lm=await getJSON('/landmarks');
    (d.names||[]).forEach(n=>{ if(n) set[n]=1; });
    (Array.isArray(lm)?lm:[]).forEach(l=>{ const n=l.curatedName||l.name; if(n) set[n]=1; });
  }catch(e){}
  hidden.value.split(/[,;|]/).map(s=>s.trim()).filter(Boolean).forEach(n=>{ set[n]=1; });
  const names=Object.keys(set).sort((a,b)=>a.localeCompare(b));
  const sig=names.join('|')+'#'+hidden.value;
  if(sig===bossSig && host.childElementCount) return;
  bossSig=sig;
  const on=new Set(hidden.value.split(/[,;|]/).map(s=>s.trim()).filter(Boolean));
  host.innerHTML=names.length?names.map(n=>'<label class="drflag" style="display:flex"><input type="checkbox" data-boss="'+esc(n)+'"'+(on.has(n)?' checked':'')+'> '+esc(n)+'</label>').join(''):'<div class="hint-row">Имён пока нет. Добавь их в редакторе Landmarks.</div>';
  host.querySelectorAll('input').forEach(el=>el.onchange=()=>{
    hidden.value=[...host.querySelectorAll('input:checked')].map(x=>x.dataset.boss).join(', ');
    bossSig='';
    postAuto('automap');
  });
}
function postAuto(id){
  const fields={};
  $$('#autoFields [data-plug="'+id+'"]').forEach(el=>{ fields[el.dataset.key]=el.value; });
  const body={id:id, fields:fields};
  fetch('/api/plugins',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(body)}).catch(()=>{});
}
let partyFieldsBuilt=false, partySig='', partyDirty=false;
function paintParty(party, plugs){
  party=party||{};
  const link=$('#partyLink'); if(link) link.textContent=party.link||'—';
  const role=$('#partyRole');
  if(role){
    const mode=party.mode==='full'?'Полный авто':party.mode==='follow_loot'?'Follower + лут':'Follower';
    const names=[party.follow].concat(party.members||[]).filter(Boolean);
    const list=names.length?names.join(', '):'группа не назначена';
    const act=party.acting==='leader'?'Ведущий. Команды только отправляю':party.acting==='follower'?'Следователь, бегу за '+(party.follow||'—'):'Без группы';
    role.textContent=act+'. Группа: '+list+(party.acting?'. '+mode:'');
  }
  const host=$('#partyFields');
  const plug=(plugs||[]).find(p=>p.id==='autofollow');
  if(host&&plug&&!partyFieldsBuilt){
    partyFieldsBuilt=true;
    host.innerHTML=(plug.fields||[]).map(function(f){
      if(f.type==='select'){
        const opts=String(f.options||'').split('|').map(function(pair){
          const cut=pair.indexOf('=');
          const val=cut<0?pair:pair.slice(0,cut);
          const label=cut<0?pair:pair.slice(cut+1);
          return '<option value="'+esc(val)+'"'+(val===f.value?' selected':'')+'>'+esc(label)+'</option>';
        }).join('');
        return '<div class="kv"><span>'+esc(f.label)+'</span><select data-party="'+esc(f.key)+'" style="width:180px">'+opts+'</select></div>';
      }
      return '<div class="kv"><span>'+esc(f.label)+'</span><input data-party="'+esc(f.key)+'" value="'+esc(f.value)+'" style="width:180px"></div>';
    }).join('');
    host.querySelectorAll('[data-party]').forEach(function(el){ el.onchange=postParty; });
  }
  const roster=$('#partyRoster');
  if(roster){
    const rows=party.players||[];
    roster.innerHTML=rows.length?rows.map(function(p){
      const duty=p.duty==='leader'?'ведущий группы':p.duty==='follower'?'следователь группы':'не в группе';
      return '<div class="kv"><span>'+esc(p.name)+'</span><span>'+duty+(p.admin?' · админ':'')+(p.area?' · '+esc(p.area):'')+'</span></div>';
    }).join(''):'<div class="hint-row">Пока никто не подключён. Имя появляется, когда персонаж в игре.</div>';
  }
  paintGroups(party);
}
function postParty(){
  const fields={};
  $$('#partyFields [data-party]').forEach(function(el){ fields[el.dataset.party]=el.value; });
  fetch('/api/plugins',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({id:'autofollow', fields:fields})}).catch(()=>{});
}
function modeLabel(mode){ return mode==='full'?'Полный авто':mode==='follow_loot'?'Follower + лут':'Только Follower'; }
function paintGroups(party){
  const host=$('#partyAdmin'); if(!host) return;
  if(partyDirty) return;
  const focus=document.activeElement;
  if(focus && host.contains(focus) && (focus.tagName==='INPUT'||focus.tagName==='SELECT'||focus.tagName==='TEXTAREA')) return;
  const groups=(party.groups||[]).slice();
  const players=party.players||[];
  const sig=JSON.stringify(groups)+'#'+players.map(function(p){ return p.name+':'+(p.duty||''); }).join('|')+'#'+(party.admin?1:0);
  if(sig===partySig && host.childElementCount) return;
  partySig=sig;
  if(!groups.length) groups.push({id:'', leader:'', members:[], mode:'follow'});
  if(!party.admin){
    const real=(party.groups||[]);
    host.innerHTML='<div class="sect">Группы</div>'+(real.length?real.map(function(g){
      return '<div class="kv"><span>'+esc(g.leader)+'</span><span>'+esc((g.members||[]).join(', '))+' · '+modeLabel(g.mode)+'</span></div>';
    }).join(''):'<div class="hint-row">Групп ещё нет. Их собирает администратор.</div>');
    return;
  }
  const names=[];
  const seen={};
  players.forEach(function(p){ if(p.name && !seen[p.name]){ seen[p.name]=1; names.push(p.name); } });
  groups.forEach(function(g){
    [g.leader].concat(g.members||[]).forEach(function(n){ if(n && !seen[n]){ seen[n]=1; names.push(n); } });
  });
  let html='<div class="sect">Группы</div><div class="hint-row">У каждого подключённого выбери роль. В группе один ведущий и до пяти следователей. Пока выбор не сохранён, список не перерисовывается.</div>';
  html+='<div class="controls" style="margin:6px 0"><button type="button" class="addbtn" id="partyRun" style="width:auto;margin:0;padding:8px 14px">Запустить у всех</button><button type="button" class="addbtn" id="partyStopAll" style="width:auto;margin:0 0 0 8px;padding:8px 14px">Остановить у всех</button></div>';
  html+=groups.map(function(g){ return groupBox(g, names); }).join('');
  html+='<div class="controls" style="margin-top:8px"><button type="button" class="addbtn" id="partyAdd" style="width:auto;margin:0;padding:8px 14px">Новая группа</button><button type="button" class="addbtn" id="partySave" style="width:auto;margin:0 0 0 8px;padding:8px 14px">Сохранить группы</button></div>';
  host.innerHTML=html;
  const run=$('#partyRun'); if(run) run.onclick=function(){ partyAction({action:'run', on:true}); };
  const stop=$('#partyStopAll'); if(stop) stop.onclick=function(){ partyAction({action:'run', on:false}); };
  const add=$('#partyAdd'); if(add) add.onclick=function(){
    const box=document.createElement('div');
    box.innerHTML=groupBox({id:'',leader:'',members:[],mode:'follow'}, names);
    const save=$('#partySave');
    if(save && save.parentNode) save.parentNode.parentNode.insertBefore(box.firstChild, save.parentNode);
    partyDirty=true;
  };
  const save=$('#partySave'); if(save) save.onclick=saveParty;
  host.querySelectorAll('select').forEach(function(el){ el.onchange=function(){ partyDirty=true; }; });
  host.querySelectorAll('.partyInvite').forEach(function(btn){ btn.onclick=function(){ partyAction({action:'invite', group:btn.dataset.group}); }; });
}
function groupBox(g, names){
  const members={};
  (g.members||[]).forEach(function(n){ members[n]=1; });
  const mode=g.mode||'follow';
  const rows=names.map(function(n){
    const role=n===g.leader?'leader':members[n]?'member':'out';
    return '<div class="kv"><span>'+esc(n)+'</span><select class="partyAssign" data-name="'+esc(n)+'" style="width:180px">'
      +'<option value="out"'+(role==='out'?' selected':'')+'>Не в группе</option>'
      +'<option value="leader"'+(role==='leader'?' selected':'')+'>Ведущий</option>'
      +'<option value="member"'+(role==='member'?' selected':'')+'>Следователь</option></select></div>';
  }).join('');
  return '<div class="partyGroup" data-id="'+esc(g.id||'')+'" style="border:1px solid var(--line);border-radius:6px;padding:8px;margin:8px 0">'
    +'<div class="kv"><span>Команда Follower</span><select class="partyMode" style="width:220px">'
    +'<option value="follow"'+(mode==='follow'?' selected':'')+'>Только Follower</option>'
    +'<option value="follow_loot"'+(mode==='follow_loot'?' selected':'')+'>Follower + Автолут</option>'
    +'<option value="full"'+(mode==='full'?' selected':'')+'>Полный авто</option></select></div>'
    +(rows||'<div class="hint-row">Никто не подключён. Подожди, пока появятся ники.</div>')
    +(g.id?'<button type="button" class="addbtn partyInvite" data-group="'+esc(g.id)+'" style="width:auto;margin-top:8px;padding:8px 14px">Пригласить в группу</button>':'<div class="hint-row">Сохрани группу, потом приглашай.</div>')
    +'</div>';
}
function readGroups(){
  return Array.prototype.map.call(document.querySelectorAll('#partyAdmin .partyGroup'), function(box){
    const modeEl=box.querySelector('.partyMode');
    let leader='';
    const members=[];
    Array.prototype.forEach.call(box.querySelectorAll('.partyAssign'), function(el){
      const name=el.dataset.name||'';
      if(!name) return;
      if(el.value==='leader' && !leader) leader=name;
      else if(el.value==='member' && members.length<5) members.push(name);
    });
    return {id:box.dataset.id||'', leader:leader, members:members, mode:modeEl?modeEl.value:'follow'};
  }).filter(function(g){ return g.leader && g.members.length; });
}
function saveParty(){
  const rows=document.querySelectorAll('#partyAdmin .partyAssign');
  if(!rows.length){
    const role=$('#partyRole');
    if(role) role.textContent='Список персонажей ещё не пришёл. Подожди и сохрани снова.';
    return;
  }
  const groups=readGroups();
  partyAction({action:'groups', groups:groups, clear:groups.length===0});
  partyDirty=false;
  partySig='';
}
function partyAction(extra){
  const body={id:'autofollow'};
  Object.keys(extra).forEach(function(k){ body[k]=extra[k]; });
  fetch('/api/plugins',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(body)}).catch(()=>{});
}

/* ── settings tab (writes radar/visual + flask via the loopback-gated /api/settings) ── */
async function loadSettings(){
  try{
    const s = await getJSON('/api/settings');
    $$('[data-set]').forEach(el=>{
      const k=el.dataset.set;
      if(el.type==='checkbox') el.checked=!!s[k];
      else if(el.classList.contains('keyin')) el.value=vkToChar(s[k]);
      else if(s[k]!==undefined) el.value=s[k];
    });
    hpBars = s.hpBars || null;
    terrain = s.terrain || null;
    gi = s.groundItems || {};
    hover = s.hoverPrice || {};
    mono = s.monoliths || {};
    ce = s.currencyExchange || {};
    renderHpBars(); renderTerrain(); renderGround(); renderHover(); renderMono(); renderExchange();
  }catch(e){}
}

/* ── ground-item pricing (nested object: POST the whole {groundItems}) ── */
let gi = null;
function renderGround(){
  if(!gi) return;
  $$('[data-gi]').forEach(el=>{
    const k=el.dataset.gi;
    if(el.type==='checkbox') el.checked=!!gi[k];
    else if(gi[k]!==undefined && gi[k]!==null) el.value=gi[k];
  });
  const cats=new Set((gi.categories||[]).map(c=>(c||'').toLowerCase()));
  $$('#giCats .chip').forEach(c=>c.classList.toggle('on', cats.has(c.dataset.gicat.toLowerCase())));
}
function saveGround(){ if(gi) saveSetting('groundItems', gi); }
function wireGround(){
  $$('[data-gi]').forEach(el=>{
    const k=el.dataset.gi;
    if(el.type==='checkbox') el.onchange=()=>{ gi=gi||{}; gi[k]=el.checked; saveGround(); };
    else if(el.type==='text') el.onchange=()=>{ gi=gi||{}; gi[k]=el.value.trim(); saveGround(); };
    else el.onchange=()=>{ const v=parseFloat(el.value); if(!isNaN(v)){ gi=gi||{}; gi[k]=v; saveGround(); } };
  });
  $$('#giCats .chip').forEach(c=>c.onclick=()=>{
    c.classList.toggle('on');
    gi=gi||{};
    gi.categories=$$('#giCats .chip.on').map(x=>x.dataset.gicat);
    saveGround();
  });
}
/* ── hover price chip (nested object: POST the whole {hoverPrice}) ── */
let hover = null;
function renderHover(){
  if(!hover) return;
  $$('[data-hv]').forEach(el=>{
    const k=el.dataset.hv;
    if(el.type==='checkbox') el.checked=!!hover[k];
    else if(hover[k]!==undefined && hover[k]!==null) el.value=hover[k];
  });
}
function saveHover(){ if(hover) saveSetting('hoverPrice', hover); }
function wireHover(){
  $$('[data-hv]').forEach(el=>{
    const k=el.dataset.hv;
    if(el.type==='checkbox') el.onchange=()=>{ hover=hover||{}; hover[k]=el.checked; saveHover(); };
    else el.onchange=()=>{ const v=parseFloat(el.value); if(!isNaN(v)){ hover=hover||{}; hover[k]=v; saveHover(); } };
  });
}
/* ── live pricing status: shows the resolved league + load state, and uses the detected league as the
      placeholder in the (blank = auto-detect) league field so the user can see what auto-detect picked. ── */
async function pollPrices(){
  try{
    const p = await getJSON('/api/prices');
    const st = $('#priceStatus'); const lg = $('#giLeague');
    if(lg && p.league) lg.placeholder = p.league + ' (auto)';
    if(st){
      st.textContent = p.loaded
        ? `${p.league||'?'} — ${p.count||0} items loaded`
        : (p.status||'loading…');
      st.style.color = p.loaded ? 'var(--good, #3ddc97)' : 'var(--ink-dim)';
    }
  }catch(e){}
}
/* ── monolith (expedition) rewards (nested object: POST the whole {monoliths}) ── */
let mono = null;
function renderMono(){
  if(!mono) return;
  $$('[data-mono]').forEach(el=>{
    const k=el.dataset.mono;
    if(el.type==='checkbox') el.checked=!!mono[k];
    else if(mono[k]!==undefined && mono[k]!==null) el.value=mono[k];
  });
}
function saveMono(){ if(mono) saveSetting('monoliths', mono); }
function wireMono(){
  $$('[data-mono]').forEach(el=>{
    const k=el.dataset.mono;
    if(el.type==='checkbox') el.onchange=()=>{ mono=mono||{}; mono[k]=el.checked; saveMono(); };
    else el.onchange=()=>{ const v=parseFloat(el.value); if(!isNaN(v)){ mono=mono||{}; mono[k]=v; saveMono(); } };
  });
}
/* ── currency exchange depth panel (nested object: POST the whole {currencyExchange}) ── */
let ce = null;
function renderExchange(){
  if(!ce) return;
  $$('[data-ce]').forEach(el=>{
    const k=el.dataset.ce;
    if(el.type==='checkbox') el.checked=!!ce[k];
    else if(ce[k]!==undefined && ce[k]!==null) el.value=ce[k];
  });
}
function saveExchange(){ if(ce) saveSetting('currencyExchange', ce); }
function wireExchange(){
  $$('[data-ce]').forEach(el=>{
    const k=el.dataset.ce;
    if(el.type==='checkbox') el.onchange=()=>{ ce=ce||{}; ce[k]=el.checked; saveExchange(); };
    else el.onchange=()=>{ const v=parseFloat(el.value); if(!isNaN(v)){ ce=ce||{}; ce[k]=v; saveExchange(); } };
  });
}
async function saveSetting(key,val){
  try{
    await fetch('/api/settings',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({[key]:val})});
    // Flash every on-page "saved" indicator (one per tab) — only the visible tab's is seen.
    $$('.saved').forEach(m=>{ m.classList.add('show'); clearTimeout(m._t); m._t=setTimeout(()=>m.classList.remove('show'),1100); });
  }catch(e){}
}
function wireSettings(){
  $$('[data-set]').forEach(el=>{
    const k=el.dataset.set;
    if(el.type==='checkbox') el.onchange=()=>saveSetting(k,el.checked);
    else if(el.classList.contains('keyin')) el.onchange=()=>{ const vk=charToVk(el.value); if(vk) saveSetting(k,vk); el.value=vkToChar(vk); };
    else if(el.tagName==='SELECT') el.onchange=()=>saveSetting(k,el.value); // string value (e.g. flask mode)
    else el.onchange=()=>{ const v=parseFloat(el.value); if(!isNaN(v)) saveSetting(k,v); };
  });
}
// Flask key inputs accept a single character ('1'-'9', letters) → Win32 VK (== ASCII of uppercase).
const charToVk = s => { const c=(s||'').trim().toUpperCase().charCodeAt(0); return isNaN(c)?0:c; };
const vkToChar = v => v ? String.fromCharCode(v) : '';

/* ── icon / HP-bar / mechanics editors (nested objects: POST the whole {styles}/{hpBars}) ── */
let styles=null, hpBars=null, terrain=null;
const ICON_KEYS=[
  ['monsterNormal','Monster · Normal'],['monsterMagic','Monster · Magic'],
  ['monsterRare','Monster · Rare'],['monsterUnique','Monster · Unique'],
  ['player','Player'],['npc','NPC'],['chestRare','Chest · Rare'],
  ['chestUnique','Chest · Unique'],['transition','Transition'],
  ['poi','Point of Interest'],['landmark','Landmark']];
const esc=s=>(s||'').replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/"/g,'&quot;');
const pct=o=>Math.round((o==null?1:o)*100);

/* ── SVG icon library (served by /api/icons): drives both the in-page previews and the picker grid. ── */
let ICONS=[]; const ICONMAP={};
async function loadIcons(){
  try{ ICONS=await getJSON('/api/icons')||[]; }catch(e){ ICONS=[]; }
  for(const k in ICONMAP) delete ICONMAP[k];
  ICONS.forEach(d=>ICONMAP[(d.name||'').toLowerCase()]=d);
}
const iconDef=name=>ICONMAP[(name||'').toLowerCase()]||null;
function iconSvg(name,color){
  const d=iconDef(name); if(!d) return '';
  const c=color||'currentColor';
  return `<svg viewBox="${d.viewBox}" preserveAspectRatio="xMidYMid meet">`
    + (d.paths||[]).map(p=>`<path d="${esc(p)}" fill="${c}"/>`).join('') + `</svg>`;
}
function pickerHtml(name,color){
  const d=iconDef(name), nm=d?d.name:(name||'Circle');
  return `<span class="iconpick" data-val="${esc(nm)}"><span class="ipreview" style="color:${color||'var(--ink)'}">`
    + iconSvg(nm,color) + `</span><span class="ipname">${esc(nm)}</span><span class="ipcar">▼</span></span>`;
}
function refreshPicker(pk,name,color){
  const d=iconDef(name), nm=d?d.name:(name||'Circle');
  pk.dataset.val=nm;
  const pv=pk.querySelector('.ipreview'); pv.style.color=color||'var(--ink)'; pv.innerHTML=iconSvg(nm,color);
  pk.querySelector('.ipname').textContent=nm;
}
let _iconPop=null;
function ensureIconPop(){
  if(_iconPop) return _iconPop;
  _iconPop=document.createElement('div'); _iconPop.id='iconPop'; document.body.appendChild(_iconPop);
  document.addEventListener('mousedown',e=>{
    if(_iconPop.classList.contains('open') && !_iconPop.contains(e.target) && !e.target.closest('.iconpick')) _iconPop.classList.remove('open');
  });
  return _iconPop;
}
function openIconPicker(anchor,current,cb){
  const pop=ensureIconPop();
  pop.innerHTML='<div class="ipop-grid">'+ICONS.map(d=>
    `<div class="ipop-cell${d.name.toLowerCase()===(current||'').toLowerCase()?' sel':''}" data-n="${esc(d.name)}" title="${esc(d.name)}">`
    + iconSvg(d.name) + `<span class="cn">${esc(d.name)}</span></div>`).join('')+'</div>';
  pop.querySelectorAll('.ipop-cell').forEach(c=>c.onclick=()=>{ pop.classList.remove('open'); cb(c.dataset.n); });
  pop.classList.add('open');
  const r=anchor.getBoundingClientRect(), pw=pop.offsetWidth, ph=pop.offsetHeight;
  let left=Math.min(r.left, innerWidth-8-pw), top=r.bottom+4;
  if(top+ph>innerHeight-8) top=Math.max(8, r.top-4-ph);
  pop.style.left=Math.max(8,left)+'px'; pop.style.top=top+'px';
}
const saveStyles=()=>{ if(styles) saveSetting('styles',styles); };
const saveHpBars=()=>{ if(hpBars) saveSetting('hpBars',hpBars); };

function renderHpBars(){
  if(!hpBars) return;
  $$('[data-hp]').forEach(el=>{ if(hpBars[el.dataset.hp]!==undefined) el.value=hpBars[el.dataset.hp]; });
  $$('[data-hpcolor]').forEach(el=>{ el.value=hpBars[el.dataset.hpcolor]||'#ffffff'; });
}
function wireHpBars(){
  $$('[data-hp]').forEach(el=>{ el.onchange=()=>{ const v=parseFloat(el.value); if(!isNaN(v)&&hpBars){ hpBars[el.dataset.hp]=v; saveHpBars(); } }; });
  $$('[data-hpcolor]').forEach(el=>{ el.onchange=()=>{ if(hpBars){ hpBars[el.dataset.hpcolor]=el.value; saveHpBars(); } }; });
}

/* ── terrain color/transparency (POSTs the whole {terrain} object; rebuilds the terrain bitmap) ── */
const saveTerrain=()=>{ if(terrain) saveSetting('terrain',terrain); };
function renderTerrain(){
  if(!terrain) return;
  $$('[data-tcolor]').forEach(el=>{ el.value=terrain[el.dataset.tcolor]||'#ffffff'; });
  $$('[data-topacity]').forEach(el=>{ el.value=Math.round((terrain[el.dataset.topacity]??1)*100); });
  $$('[data-topv]').forEach(el=>{ el.textContent=Math.round((terrain[el.dataset.topv]??1)*100)+'%'; });
}
function wireTerrain(){
  $$('[data-tcolor]').forEach(el=>{ el.onchange=()=>{ if(terrain){ terrain[el.dataset.tcolor]=el.value; saveTerrain(); } }; });
  $$('[data-topacity]').forEach(el=>{
    const k=el.dataset.topacity, v=$(`[data-topv="${k}"]`);
    el.oninput=()=>{ if(v) v.textContent=el.value+'%'; };
    el.onchange=()=>{ if(terrain){ terrain[k]=(+el.value)/100; saveTerrain(); } };
  });
}

function iconRow(key,label,o){
  return `<div class="stylerow" data-k="${key}">
    <label class="sw"><input type="checkbox" class="i-en"${o.enabled?' checked':''}><span class="track"></span><span class="knob"></span></label>
    <span class="nm">${label}</span>
    ${pickerHtml(o.shape,o.color)}
    <input type="color" class="i-color" value="${o.color||'#ffffff'}">
    <input type="range" class="op i-op" min="0" max="100" value="${pct(o.opacity)}">
    <span class="opv">${pct(o.opacity)}%</span>
    <input type="number" class="numin sz i-size" step="0.1" min="0.5" value="${o.size}">
  </div>`;
}
function renderIcons(){
  if(!styles){ $('#iconStyles').innerHTML=''; return; }
  $('#iconStyles').innerHTML=ICON_KEYS.map(([k,l])=>iconRow(k,l,styles[k]||{})).join('');
  $$('#iconStyles .stylerow').forEach(row=>{
    const o=styles[row.dataset.k]; if(!o) return;
    const pk=row.querySelector('.iconpick');
    row.querySelector('.i-en').onchange=e=>{ o.enabled=e.target.checked; saveStyles(); };
    pk.onclick=()=>openIconPicker(pk,o.shape,n=>{ o.shape=n; refreshPicker(pk,n,o.color); saveStyles(); });
    row.querySelector('.i-color').onchange=e=>{ o.color=e.target.value; refreshPicker(pk,o.shape,o.color); saveStyles(); };
    const op=row.querySelector('.i-op'), opv=row.querySelector('.opv');
    op.oninput=()=>{ opv.textContent=op.value+'%'; };
    op.onchange=()=>{ o.opacity=(+op.value)/100; saveStyles(); };
    row.querySelector('.i-size').onchange=e=>{ const v=parseFloat(e.target.value); if(!isNaN(v)){ o.size=v; saveStyles(); } };
  });
}

/* Entity categories a mechanic rule can be gated to (value = Poe2Live.EntityCategory name). Empty
   selection = applies to every category. Labels are friendlier than the raw enum names. */
const MECH_CATS=[['Monster','Monsters'],['Chest','Chests'],['Other','Misc / POI'],
  ['Object','Terrain'],['Npc','NPCs'],['Transition','Transitions']];
function mechRow(m,i){
  const cats=m.categories||[];
  return `<div class="mechrow" data-i="${i}">
    <div class="top">
      <label class="sw"><input type="checkbox" class="m-en"${m.enabled?' checked':''}><span class="track"></span><span class="knob"></span></label>
      <input class="mname" placeholder="Name (e.g. Expedition)" value="${esc(m.name)}">
      <button class="delbtn m-del">Remove</button>
    </div>
    <input class="matchin m-match" placeholder="match terms, comma-separated (e.g. Strongbox, StrongBoxes)" value="${esc((m.match||[]).join(', '))}">
    <div class="mcats"><span class="mcats-lbl">Applies to</span>${MECH_CATS.map(([v,l])=>
      `<label class="catchip${cats.includes(v)?' on':''}"><input type="checkbox" class="m-cat" data-cat="${v}"${cats.includes(v)?' checked':''}>${l}</label>`).join('')}
      <span class="mcats-hint">${cats.length?'':'all types'}</span></div>
    <div class="ctl">
      ${pickerHtml(m.shape,m.color)}
      <input type="color" class="m-color" value="${m.color||'#ffffff'}">
      <input type="range" class="op m-op" min="0" max="100" value="${pct(m.opacity)}">
      <span class="opv">${pct(m.opacity)}%</span>
      <input type="number" class="numin sz m-size" step="0.1" min="0.5" value="${m.size}">
    </div>
  </div>`;
}
function renderMechanics(){
  if(!styles){ $('#mechList').innerHTML=''; return; }
  styles.mechanics=styles.mechanics||[];
  $('#mechList').innerHTML=styles.mechanics.map((m,i)=>mechRow(m,i)).join('');
  $$('#mechList .mechrow').forEach(row=>{
    const m=styles.mechanics[+row.dataset.i]; if(!m) return;
    const pk=row.querySelector('.iconpick');
    row.querySelector('.m-en').onchange=e=>{ m.enabled=e.target.checked; saveStyles(); };
    row.querySelector('.mname').onchange=e=>{ m.name=e.target.value; saveStyles(); };
    row.querySelector('.m-match').onchange=e=>{ m.match=e.target.value.split(',').map(s=>s.trim()).filter(Boolean); saveStyles(); };
    row.querySelectorAll('.m-cat').forEach(cb=>{ cb.onchange=()=>{
      m.categories=[...row.querySelectorAll('.m-cat:checked')].map(c=>c.dataset.cat);
      cb.closest('.catchip').classList.toggle('on',cb.checked);
      const h=row.querySelector('.mcats-hint'); if(h) h.textContent=m.categories.length?'':'all types';
      saveStyles(); }; });
    pk.onclick=()=>openIconPicker(pk,m.shape,n=>{ m.shape=n; refreshPicker(pk,n,m.color); saveStyles(); });
    row.querySelector('.m-color').onchange=e=>{ m.color=e.target.value; refreshPicker(pk,m.shape,m.color); saveStyles(); };
    const op=row.querySelector('.m-op'), opv=row.querySelector('.opv');
    op.oninput=()=>{ opv.textContent=op.value+'%'; };
    op.onchange=()=>{ m.opacity=(+op.value)/100; saveStyles(); };
    row.querySelector('.m-size').onchange=e=>{ const v=parseFloat(e.target.value); if(!isNaN(v)){ m.size=v; saveStyles(); } };
    row.querySelector('.m-del').onclick=()=>{ styles.mechanics.splice(+row.dataset.i,1); renderMechanics(); saveStyles(); };
  });
}
/* ── Rules tab: unified Display Rules + Hidden cull patterns ── */
let hidden=[], drules=[];
function flashF(){ const m=$('#savedMsgF'); if(!m) return; m.classList.add('show'); clearTimeout(m._t); m._t=setTimeout(()=>m.classList.remove('show'),1100); }
async function postHidden(body){ try{ await fetch('/api/hidden',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(body)}); flashF(); }catch(e){} }
async function loadFilters(){
  await loadModVocab();   // populate the mods autocomplete BEFORE rendering rule rows reference it
  await loadDrules();
  try{ const h=await getJSON('/api/hidden'); hidden=h.patterns||[]; }catch(e){ hidden=[]; }
  renderHidden();
}
/* The persistent monster-mod catalog feeds the <datalist> the Mods matcher autocompletes against, so
   you can pick a known aura/buff id instead of recalling it. Refreshed each time the Rules tab loads. */
async function loadModVocab(){
  let mods=[]; try{ const r=await getJSON('/api/mods'); mods=(r&&r.mods)||[]; }catch(_){ mods=[]; }
  let dl=document.getElementById('modVocab');
  if(!dl){ dl=document.createElement('datalist'); dl.id='modVocab'; document.body.appendChild(dl); }
  dl.innerHTML=mods.map(m=>`<option value="${esc(m)}">`).join('');
}

/* ── Display Rules: the unified ordered ruleset. The page holds the array, edits it, and re-POSTs
   the WHOLE list on any change (add / remove / reorder / toggle / field) — same pattern styles used. ── */
const DR_CATS=['Monster','Chest','Npc','Object','Other','Transition','Player','Tile'];
const DR_SELECTS=[['rarity','Rarity',['Normal','Magic','Rare','Unique']],['reaction','Reaction',['Hostile','Friendly']],
  ['life','Life',['Alive','Dead']],['chest','Chest',['Opened','Unopened']],['poi','POI',['Yes','No']],['encounter','Encounter',['Active','Complete']]];
async function saveDrules(){ try{ await fetch('/api/display-rules',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({rules:drules})}); flashF(); }catch(e){} }
async function loadDrules(){ try{ const r=await getJSON('/api/display-rules'); drules=r.rules||[]; }catch(e){ drules=[]; } renderDrules(); }
function drSel(f,l,o,cur){ return `<label class="drsel">${l}<select class="dr-cond" data-f="${f}"><option value=""${!cur?' selected':''}>any</option>`
  +o.map(x=>`<option${cur===x?' selected':''}>${x}</option>`).join('')+`</select></label>`; }
/* Concise matcher→action summary shown on the collapsed row so the list stays scannable. */
function drSummary(r){
  const p=[];
  p.push((r.categories&&r.categories.length)?r.categories.join('/'):'any type');
  if(r.match&&r.match.length) p.push('“'+r.match.join(', ')+'”');
  if(r.mods&&r.mods.length) p.push('mods: '+r.mods.join(', '));
  ['rarity','reaction','life','chest','poi','encounter'].forEach(f=>{ if(r[f]) p.push(r[f]); });
  return esc(p.join(' · '));
}
function drRow(r,i){
  const open=!!r._open, cats=r.categories||[];
  const badges=(r.hide?'<span class="drbadge hide">hide</span>':'')
    +(r.navigable?'<span class="drbadge">path</span>':'');
  const body=open?`<div class="drbody">
      <div class="top"><input class="mname dr-name" value="${esc(r.name)}" placeholder="rule name"></div>
      <input class="matchin dr-match" placeholder="match: metadata terms, comma-separated (blank = any)" value="${esc((r.match||[]).join(', '))}">
      <input class="matchin dr-mods" list="modVocab" placeholder="monster mods: aura/buff terms, comma-separated (e.g. Aura, ManaSiphon) — blank = any" value="${esc((r.mods||[]).join(', '))}">
      <div class="mcats"><span class="mcats-lbl">Type</span>${DR_CATS.map(c=>
        `<label class="catchip${cats.includes(c)?' on':''}"><input type="checkbox" class="dr-cat" data-cat="${c}"${cats.includes(c)?' checked':''}>${c}</label>`).join('')}</div>
      <div class="drconds">${DR_SELECTS.map(([f,l,o])=>drSel(f,l,o,r[f])).join('')}</div>
      <div class="ctl">
        <label class="drflag dr-hideflag" title="hide matching entities entirely"><input type="checkbox" class="dr-hide"${r.hide?' checked':''}> Hide</label>
        ${pickerHtml(r.shape,r.color)}
        <input type="color" class="dr-color" value="${r.color||'#ffffff'}">
        <input type="range" class="op dr-op" min="0" max="100" value="${pct(r.opacity)}"><span class="opv">${pct(r.opacity)}%</span>
        <input type="number" class="numin sz dr-size" step="0.1" min="0.5" value="${r.size}">
        <input class="mname dr-label" style="flex:1;min-width:70px" value="${esc(r.label||'')}" placeholder="label (optional)">
        <label class="drflag" title="qualify as an auto-path navigation target"><input type="checkbox" class="dr-nav"${r.navigable?' checked':''}> Auto-path</label>
      </div>
    </div>`:'';
  return `<div class="mechrow drrow${r.hide?' hideon':''}${open?' open':''}${r.enabled?'':' off'}" data-i="${i}">
    <div class="drhead">
      <label class="sw" title="enabled"><input type="checkbox" class="dr-en"${r.enabled?' checked':''}><span class="track"></span><span class="knob"></span></label>
      <span class="drcaret">${open?'▾':'▸'}</span>
      <span class="drswatch" style="color:${r.color||'#fff'}">${r.hide?'':iconSvg(r.shape,r.color)}</span>
      <span class="drnm">${esc(r.name||'(unnamed)')}</span>
      <span class="drsum">${drSummary(r)}</span>
      <span class="drbadges">${badges}</span>
      <span class="drord"><button class="ordbtn dr-up" title="higher precedence">▲</button><button class="ordbtn dr-dn" title="lower precedence">▼</button></span>
      <button class="delbtn dr-del" title="remove">✕</button>
    </div>
    ${body}
  </div>`;
}
function renderDrules(){
  const host=$('#drList'); if(!host) return;
  host.innerHTML = drules.length ? drules.map(drRow).join('') : '<div class="row"><div class="rl hint-row">No display rules yet. Add one below.</div></div>';
  $$('#drList .drrow').forEach(row=>{
    const i=+row.dataset.i, r=drules[i]; if(!r) return;
    const save=saveDrules;
    // Header (always present): click anywhere except a control toggles expand.
    row.querySelector('.drhead').onclick=e=>{ if(e.target.closest('input,button,select,label,.drord')) return; r._open=!r._open; renderDrules(); };
    row.querySelector('.dr-en').onchange=e=>{ r.enabled=e.target.checked; row.classList.toggle('off',!r.enabled); save(); };
    row.querySelector('.dr-up').onclick=()=>{ if(i>0){ const t=drules[i-1]; drules[i-1]=drules[i]; drules[i]=t; renderDrules(); save(); } };
    row.querySelector('.dr-dn').onclick=()=>{ if(i<drules.length-1){ const t=drules[i+1]; drules[i+1]=drules[i]; drules[i]=t; renderDrules(); save(); } };
    row.querySelector('.dr-del').onclick=()=>{ drules.splice(i,1); renderDrules(); save(); };
    if(!r._open) return; // body controls only exist when expanded
    const pk=row.querySelector('.iconpick');
    row.querySelector('.dr-name').onchange=e=>{ r.name=e.target.value; save(); };
    row.querySelector('.dr-match').onchange=e=>{ r.match=e.target.value.split(',').map(s=>s.trim()).filter(Boolean); save(); };
    row.querySelector('.dr-mods').onchange=e=>{ r.mods=e.target.value.split(',').map(s=>s.trim()).filter(Boolean); save(); };
    row.querySelectorAll('.dr-cat').forEach(cb=>cb.onchange=()=>{ r.categories=[...row.querySelectorAll('.dr-cat:checked')].map(c=>c.dataset.cat); cb.closest('.catchip').classList.toggle('on',cb.checked); save(); });
    row.querySelectorAll('.dr-cond').forEach(sel=>sel.onchange=()=>{ r[sel.dataset.f]=sel.value||null; save(); });
    row.querySelector('.dr-hide').onchange=e=>{ r.hide=e.target.checked; row.classList.toggle('hideon',r.hide); save(); };
    pk.onclick=()=>openIconPicker(pk,r.shape,n=>{ r.shape=n; refreshPicker(pk,n,r.color); save(); });
    row.querySelector('.dr-color').onchange=e=>{ r.color=e.target.value; refreshPicker(pk,r.shape,r.color); save(); };
    const op=row.querySelector('.dr-op'),opv=row.querySelector('.opv'); op.oninput=()=>opv.textContent=op.value+'%'; op.onchange=()=>{ r.opacity=(+op.value)/100; save(); };
    row.querySelector('.dr-size').onchange=e=>{ const v=parseFloat(e.target.value); if(!isNaN(v)){ r.size=v; save(); } };
    row.querySelector('.dr-label').onchange=e=>{ r.label=e.target.value; save(); };
    row.querySelector('.dr-nav').onchange=e=>{ r.navigable=e.target.checked; save(); };
  });
}
$('#drAdd')?.addEventListener('click',()=>{ drules.push({enabled:true,name:'New rule',categories:[],match:[],shape:'Circle',color:'#ffd926',opacity:1,size:4,_open:true}); renderDrules(); saveDrules(); });

/* ── Add-rule picker: browse the area's live ENTITIES + terrain TILE names + monster MODS, filter,
   click to seed a rule (entity → entity rule by category; tile → Tile rule; mod → Monster rule whose
   Mods matcher targets that affix id). Removes the guesswork of typing metadata/mod ids. ── */
let _pickEl=null, _pickEnts=[], _pickTiles=[], _pickKind='all', _pickQ='';
const lastSeg=s=>((s||'').split('/').pop()||'').replace(/@\d+$/,'').replace(/\.tdt$/i,'');
function ensurePick(){
  if(_pickEl) return _pickEl;
  _pickEl=document.createElement('div'); _pickEl.id='pickPop';
  _pickEl.innerHTML=`<div class="pickbox">
    <div class="pickhead">
      <input id="pickSearch" type="search" placeholder="filter by name / metadata / tile path / mod id…">
      <span class="pickkinds"><button class="chip on" data-k="all">All</button><button class="chip" data-k="entity">Entities</button><button class="chip" data-k="tile">Tiles</button><button class="chip" data-k="mod">Mods</button></span>
      <button class="pickclose" title="close">✕</button>
    </div>
    <div class="picklist" id="pickList"></div>
    <div class="pickfoot">Click a target to add a rule for it (opens expanded to refine). Entities seed an entity rule; tiles seed a Tile rule; mods seed a Monster rule matching that affix.</div>
  </div>`;
  document.body.appendChild(_pickEl);
  _pickEl.querySelector('.pickclose').onclick=()=>_pickEl.classList.remove('open');
  _pickEl.onclick=e=>{ if(e.target===_pickEl) _pickEl.classList.remove('open'); };
  _pickEl.querySelector('#pickSearch').oninput=e=>{ _pickQ=e.target.value.toLowerCase(); renderPick(); };
  _pickEl.querySelectorAll('.pickkinds .chip').forEach(c=>c.onclick=()=>{ _pickKind=c.dataset.k; _pickEl.querySelectorAll('.pickkinds .chip').forEach(x=>x.classList.toggle('on',x===c)); renderPick(); });
  return _pickEl;
}
async function openPicker(){
  const pop=ensurePick(); pop.classList.add('open');
  _pickQ=''; _pickKind='all';
  pop.querySelector('#pickSearch').value=''; pop.querySelectorAll('.pickkinds .chip').forEach((x,j)=>x.classList.toggle('on',j===0));
  $('#pickList').innerHTML='<div class="pickempty">Loading…</div>';
  try{ _pickEnts=await getJSON('/entities?limit=1000')||[]; }catch(_){ _pickEnts=[]; }
  try{ const t=await getJSON('/api/tiles'); _pickTiles=(t&&t.tiles)||[]; }catch(_){ _pickTiles=[]; }
  renderPick(); pop.querySelector('#pickSearch').focus();
}
/* Aggregate the live entities' affix-mod ids into distinct rows: one per mod id, with a carrier
   count and a few example monster names — so you can see which auras/buffs are actually in the zone
   right now and pick one to track. (Each entity lists a mod id at most once, so count = #monsters.) */
function pickMods(){
  const map=new Map(); // modId -> {count, names:Set}
  _pickEnts.forEach(e=>{ (e.mods||[]).forEach(m=>{ if(!m)return; let v=map.get(m); if(!v){v={count:0,names:new Set()}; map.set(m,v);} v.count++; const nm=e.name||lastSeg(e.metadata); if(nm) v.names.add(nm); }); });
  return [...map.entries()].sort((a,b)=>b[1].count-a[1].count).map(([m,v])=>({
    kind:'mod', cat:'Mod', name:m, modId:m, count:v.count,
    sub:[...v.names].slice(0,4).join(', ')||'monster affix',
  }));
}
function pickItems(){
  const q=_pickQ, out=[];
  if(_pickKind==='all'||_pickKind==='entity'){
    const seen=new Set();
    _pickEnts.forEach(e=>{ const k=e.category+'|'+e.metadata; if(seen.has(k))return; seen.add(k);
      if(q && !((e.metadata||'').toLowerCase().includes(q)||(e.name||'').toLowerCase().includes(q)||(e.category||'').toLowerCase().includes(q)))return;
      out.push({kind:'entity',cat:e.category,name:e.name||lastSeg(e.metadata),sub:e.metadata,rarity:e.rarity}); });
  }
  if(_pickKind==='all'||_pickKind==='tile'){
    _pickTiles.forEach(p=>{ if(q && !p.toLowerCase().includes(q))return; out.push({kind:'tile',cat:'Tile',name:lastSeg(p),sub:p}); });
  }
  if(_pickKind==='all'||_pickKind==='mod'){
    pickMods().forEach(it=>{ if(q && !(it.name.toLowerCase().includes(q)||it.sub.toLowerCase().includes(q)))return; out.push(it); });
  }
  return out;
}
function renderPick(){
  const items=pickItems(), list=$('#pickList');
  list.innerHTML = items.length ? items.slice(0,600).map((it,i)=>
    `<div class="pickrow" data-i="${i}"><span class="pickbadge ${it.kind}">${it.kind==='tile'?'TILE':it.kind==='mod'?'MOD':esc(it.cat)}</span>`
    +`<span class="picknm">${esc(it.name)}</span><span class="picksub">${esc(it.sub)}</span>`
    +(it.kind==='mod'?`<span class="pickcount">×${it.count}</span>`:'')
    +(it.rarity&&it.rarity!=='NonMonster'?`<span class="pickrar">${esc(it.rarity)}</span>`:'')+`</div>`).join('')
    : `<div class="pickempty">No matches${(_pickEnts.length+_pickTiles.length===0)?' — are you in game?':''}.</div>`;
  $$('#pickList .pickrow').forEach(row=>row.onclick=()=>pickItem(items[+row.dataset.i]));
}
function pickItem(it){
  if(!it) return;
  let r;
  if(it.kind==='tile')
    r={enabled:true,name:it.name,categories:['Tile'],match:[lastSeg(it.sub)],shape:'Diamond',color:'#f259f2',opacity:1,size:5,navigable:true,_open:true};
  else if(it.kind==='mod')
    r={enabled:true,name:it.name,categories:['Monster'],match:[],mods:[it.modId],shape:'Star',color:'#26d9c0',opacity:1,size:6,_open:true};
  else
    r={enabled:true,name:it.name,categories:[it.cat],match:[lastSeg(it.sub)],shape:'Star',color:'#ffd926',opacity:1,size:6,_open:true};
  drules.unshift(r); renderDrules(); saveDrules();
  _pickEl.classList.remove('open');
  const first=$('#drList .drrow'); if(first) first.scrollIntoView({block:'center'});
}
$('#drPick')?.addEventListener('click',openPicker);
function renderHidden(){
  $('#hideList').innerHTML = hidden.length ? hidden.map(p=>
    `<span class="chip on" data-p="${esc(p)}">${esc(p)} <b style="margin-left:5px;cursor:pointer">&#10005;</b></span>`).join('')
    : '<span style="color:var(--ink-faint);font-size:11px;font-style:italic">Nothing hidden.</span>';
  $$('#hideList .chip').forEach(c=>c.querySelector('b').onclick=()=>{ postHidden({remove:c.dataset.p}).then(loadFilters); });
}
$('#hideAdd').onclick=()=>{
  const p=$('#hidePattern').value.trim(); if(!p) return;
  $('#hidePattern').value='';
  postHidden({add:p}).then(loadFilters);
};
$('#hidePattern').onkeydown=e=>{ if(e.key==='Enter') $('#hideAdd').click(); };

/* ── Landmarks tab: view/edit the curated map-label table (baked + user overlay) + import/export ── */
let lmEntries=[], lmAreaOnly=true, lmQ='';
function flashL(){ const m=$('#savedMsgL'); if(!m) return; m.classList.add('show'); clearTimeout(m._t); m._t=setTimeout(()=>m.classList.remove('show'),1100); }
async function loadLandmarks(){
  try{ const r=await getJSON('/api/landmarks'); lmEntries=r.entries||[]; }catch(e){ lmEntries=[]; }
  const a=$('#lmArea'); if(a && !a.value) a.value=(state&&state.areaCode)||'';
  renderLandmarks();
}
async function postLandmarks(body){
  try{ const r=await fetch('/api/landmarks',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(body)}); const j=await r.json(); if(j&&j.entries) lmEntries=j.entries; flashL(); }catch(e){}
  renderLandmarks();
}
function lmRow(e){
  const badge=e.suppressed?'hidden':e.source;
  const del=e.suppressed?'Restore':(e.source==='user'?'Remove':'Hide');
  return `<div class="lmrow${e.suppressed?' sup':''}" data-area="${esc(e.area)}" data-pat="${esc(e.pattern)}">
    <span class="lmbadge ${badge}">${badge}</span>
    <span class="lmarea">${esc(e.area)}</span>
    <input class="mname lmlabel" value="${esc(e.label||'')}" placeholder="${e.suppressed?'(hidden)':'label'}">
    <span class="lmpath" title="${esc(e.pattern)}">${esc(e.pattern)}</span>
    <button class="delbtn lm-del">${del}</button>
  </div>`;
}
function renderLandmarks(){
  const host=$('#lmList'); if(!host) return;
  const area=(state&&state.areaCode)||'';
  const rows=lmEntries.filter(e=>{
    if(lmAreaOnly && e.area!=='*' && e.area!==area) return false;
    if(lmQ){ if(!((e.area+' '+e.pattern+' '+(e.label||'')).toLowerCase().includes(lmQ))) return false; }
    return true;
  });
  host.innerHTML = rows.length ? rows.map(lmRow).join('')
    : `<div class="row"><div class="rl hint-row">No curated landmarks${lmAreaOnly?' for this area ('+esc(area||'—')+')':''}. Add one below${lmAreaOnly?', or turn off &ldquo;This area only&rdquo;':''}.</div></div>`;
  $$('#lmList .lmrow').forEach(row=>{
    const area=row.dataset.area, pat=row.dataset.pat, e=lmEntries.find(x=>x.area===area&&x.pattern===pat); if(!e) return;
    row.querySelector('.lmlabel').onchange=ev=>postLandmarks({set:{area,pattern:pat,label:ev.target.value}});
    row.querySelector('.lm-del').onclick=()=>{
      if(e.suppressed || e.source==='user') postLandmarks({remove:{area,pattern:pat}}); // restore baked / delete user
      else postLandmarks({set:{area,pattern:pat,label:null}});                          // suppress a baked entry
    };
  });
}
$('#lmSearch')?.addEventListener('input',e=>{ lmQ=e.target.value.toLowerCase(); renderLandmarks(); });
$('#lmAreaOnly')?.addEventListener('click',()=>{ lmAreaOnly=!lmAreaOnly; $('#lmAreaOnly').classList.toggle('on',lmAreaOnly); renderLandmarks(); });
$('#lmAdd')?.addEventListener('click',()=>{
  const area=($('#lmArea').value||'').trim(), pat=($('#lmPat').value||'').trim(), label=($('#lmLabel').value||'').trim();
  if(!area||!pat||!label) return;
  $('#lmPat').value=''; $('#lmLabel').value='';
  postLandmarks({set:{area,pattern:pat,label}});
});
$('#lmExport')?.addEventListener('click',async()=>{
  try{ const txt=await (await fetch('/api/landmarks?export=1',{cache:'no-store'})).text();
    const a=document.createElement('a'); a.href=URL.createObjectURL(new Blob([txt],{type:'application/json'}));
    a.download='CustomLandmarks.json'; a.click(); URL.revokeObjectURL(a.href);
  }catch(e){}
});
$('#lmImport')?.addEventListener('click',()=>{
  const inp=document.createElement('input'); inp.type='file'; inp.accept='.json,application/json';
  inp.onchange=()=>{ const f=inp.files&&inp.files[0]; if(!f) return; const rd=new FileReader();
    rd.onload=()=>{ try{ postLandmarks({import:JSON.parse(rd.result)}); }catch(_){ alert('Invalid JSON file'); } };
    rd.readAsText(f); };
  inp.click();
});

/* ── atlas tab (read-only inspection of the map-data we can read) ── */
let atlasOptsWired=false, atlasGroupsData=[];
async function wireAtlasOpts(){
  let s; try{ s=await getJSON('/api/settings'); }catch(e){ return; }
  document.querySelectorAll('#atlasOpts [data-atset]').forEach(el=>{
    const k=el.dataset.atset;
    if(el.type==='checkbox'){ el.checked=!!s[k]; el.onchange=()=>saveSetting(k,el.checked); }
    else { el.value=s[k]; el.onchange=()=>saveSetting(k, parseFloat(el.value)); }
  });
  atlasGroupsData = Array.isArray(s.atlasGroups) ? s.atlasGroups.map(g=>({name:g.name||'',color:g.color||'#E0B341',maps:(g.maps||[]).slice()})) : [];
  renderAtlasGroups();
}
function saveAtlasGroups(){ saveSetting('atlasGroups', atlasGroupsData); }
function renderAtlasGroups(){
  const box=document.querySelector('#atlasGroups'); if(!box) return;
  if(atlasGroupsData.length===0){ box.innerHTML='<span class="hint-row" style="opacity:.6">No groups. Maps in a group draw in its colour when tracked.</span>'; return; }
  box.innerHTML = atlasGroupsData.map((g,i)=>
    '<div style="display:grid;grid-template-columns:130px 44px 1fr 60px;gap:8px;align-items:start;padding:5px 0;border-bottom:1px solid var(--line)">'
    +'<input data-gi="'+i+'" data-gf="name" value="'+esc(g.name)+'" placeholder="group name" style="width:100%">'
    +'<input data-gi="'+i+'" data-gf="color" type="color" value="'+esc(g.color)+'" style="width:40px;height:28px;padding:0;border:none;background:none">'
    +'<textarea data-gi="'+i+'" data-gf="maps" rows="2" placeholder="one map name per line" style="width:100%;resize:vertical">'+esc((g.maps||[]).join('\n'))+'</textarea>'
    +'<button class="chip" data-gdel="'+i+'">Delete</button></div>'
  ).join('');
  box.querySelectorAll('[data-gf]').forEach(el=>{
    const i=+el.dataset.gi, f=el.dataset.gf;
    el.onchange=()=>{ if(f==='maps') atlasGroupsData[i].maps=el.value.split('\n').map(x=>x.trim()).filter(Boolean); else atlasGroupsData[i][f]=el.value; saveAtlasGroups(); };
  });
  box.querySelectorAll('[data-gdel]').forEach(b=>b.onclick=()=>{ atlasGroupsData.splice(+b.dataset.gdel,1); renderAtlasGroups(); saveAtlasGroups(); });
}
document.querySelector('#atlasGroupAdd')?.addEventListener('click',()=>{ atlasGroupsData.push({name:'New group',color:'#E0B341',maps:[]}); renderAtlasGroups(); saveAtlasGroups(); });
async function loadAtlas(){
  $('#atlasStatus').textContent='reading…';
  if(!atlasOptsWired){ atlasOptsWired=true; wireAtlasOpts(); }
  try{ atlasData=await getJSON('/api/atlas'); }catch(e){ atlasData={located:false,note:'request failed'}; }
  renderAtlas();
}
function renderAtlas(){
  const d=atlasData; if(!d){ return; }
  const st=$('#atlasStatus'); const nd=d.nodes;
  if(!(nd&&nd.total)) st.textContent = d.note || 'Open the Atlas in-game, then Refresh';
  else st.textContent = nd.total+' nodes · '+nd.hasContent+' with content · '
        +(d.allKinds?.length||0)+' kind / '+(d.allTags?.length||0)+' content / '+(d.allMaps?.length||0)+' map filters';
  // Seed active rules from the overlay (once): tracked + arrow sets. Then render the filter table.
  if(atlasHl===null){ atlasHl=new Set((d.highlightTags||[]).map(t=>t.toLowerCase())); atlasNav=new Set((d.navTags||[]).map(t=>t.toLowerCase())); atlasArrow=new Set((d.arrowTags||[]).map(t=>t.toLowerCase())); }
  renderAtlasHighlight(d);
}
// Biome index → friendly-ish label (best-effort; index is the ground truth).
const BIOMES=['Grass','Sand','Swamp','Forest','Snow','Stone','Volcanic','Coast','Cave','Vaal','Water','Desert','Special'];
const biomeName=i=>(i>=0&&i<BIOMES.length)?BIOMES[i]:('biome '+i);

// Highlight-rule chips: one per distinct content tag on the atlas. Click to toggle → ONLY matching maps
// are drawn in-game. Active set is pushed to the overlay (persisted there).
// Classify a filter row into a category for the table (and grouping/colour).
function catContent(t){ const s=t.toLowerCase(); if(/not shown|\[dnt\]/.test(s))return'Hidden'; if(/boss/.test(s))return'Boss'; if(/influence/.test(s))return'Influence'; return'Mechanic'; }
function catMap(t){ const s=t.toLowerCase(); if(/citadel/.test(s))return'Citadel'; if(/tower/.test(s))return'Tower'; if(/temple/.test(s))return'Temple'; if(/vaal/.test(s))return'Vaal'; return'Map'; }
// Per-category colour (badge tint).
const CATCOL={Boss:'#e0533a',Mechanic:'#3ca0ff',Influence:'#a06cff',Hidden:'#ff5db1',Citadel:'#e0b341',Tower:'#2fb6a8',Temple:'#d98a2b',Vaal:'#c0395a',Unique:'#c678dd',Merchant:'#5aa9e6',Map:'#8a93a0',Type:'#d98a2b'};
function catBadge(cat){ const c=CATCOL[cat]||'#8a93a0'; return '<span style="display:inline-block;padding:1px 8px;border-radius:10px;font-size:11px;font-weight:600;background:'+c+'26;color:'+c+';border:1px solid '+c+'66">'+esc(cat)+'</span>'; }
// Build the unified filter list (content + map) with {title,count,cat,group}.
function atlasFilterRows(d){
  const rows=[];
  // Kind rows first: tracking one (e.g. "Tower") rings + routes to EVERY map of that archetype.
  (d.allKinds||[]).forEach(t=>rows.push({title:t.tag,count:t.count,group:'Kind',cat:t.tag}));
  // Type rows (#7): maps.json type/tags — unique / lineage / arbiter. One-click route-to-all-of-a-kind.
  (d.allDataTags||[]).forEach(t=>rows.push({title:t.tag,count:t.count,group:'Type',cat:'Type'}));
  (d.allTags||[]).forEach(t=>rows.push({title:t.tag,count:t.count,group:'Content',cat:catContent(t.tag),desc:t.desc}));
  (d.allMaps||[]).forEach(t=>rows.push({title:t.tag,count:t.count,group:'Map',cat:catMap(t.tag)}));
  return rows;
}
let atlasHlSort={key:'count',dir:-1};
function renderAtlasHighlight(d){
  const box=$('#atlasHlTable'); if(!box) return;
  let rows=atlasFilterRows(d);
  if(rows.length===0){ box.innerHTML='<span class="hint-row" style="padding:8px;display:block">No filters yet (open the Atlas + Refresh).</span>'; updateHlCount(); return; }
  if(atlasGroup!=='all') rows=rows.filter(r=>r.group===atlasGroup);
  const flt=($('#atlasHlFilter')?.value||'').trim().toLowerCase();
  if(flt) rows=rows.filter(r=>r.title.toLowerCase().includes(flt)||r.cat.toLowerCase().includes(flt)||r.group.toLowerCase().includes(flt));
  if(atlasHlSelOnly) rows=rows.filter(r=>{const k=r.title.toLowerCase(); return atlasHl.has(k)||atlasNav.has(k)||atlasArrow.has(k);});
  const k=atlasHlSort.key, dir=atlasHlSort.dir;
  rows.sort((a,b)=>{
    const ak=a.title.toLowerCase(), bk=b.title.toLowerCase();
    let v;
    if(k==='count') v=a.count-b.count;
    else if(k==='trk') v=(atlasHl.has(ak)?1:0)-(atlasHl.has(bk)?1:0);
    else if(k==='nav') v=(atlasNav.has(ak)?1:0)-(atlasNav.has(bk)?1:0);
    else if(k==='arw') v=(atlasArrow.has(ak)?1:0)-(atlasArrow.has(bk)?1:0);
    else v=(''+a[k]).localeCompare(''+b[k]);
    return v*dir || a.title.localeCompare(b.title);
  });
  const sa=key=> atlasHlSort.key===key ? (atlasHlSort.dir<0?' ▼':' ▲') : '';
  const cell='display:grid;grid-template-columns:30px 30px 34px 1fr 50px 90px;gap:8px;align-items:center;padding:5px 9px';
  let html='<div style="'+cell+';position:sticky;top:0;background:var(--panel,#1a1a1a);border-bottom:1px solid var(--line);font-weight:600;font-size:11px;text-transform:uppercase;opacity:.75">'
    +'<span data-sort="trk" title="Highlight: ring the map in-game (click to sort)" style="cursor:pointer">&#9745;'+sa('trk')+'</span>'
    +'<span data-sort="nav" title="Nav-to: draw a route to it (click to sort)" style="cursor:pointer">&#8674;'+sa('nav')+'</span>'
    +'<span data-sort="arw" title="Arrow: edge arrow toward it when off-screen (click to sort)" style="cursor:pointer">&#10148;'+sa('arw')+'</span>'
    +'<span data-sort="title" style="cursor:pointer">Title'+sa('title')+'</span>'
    +'<span data-sort="count" style="cursor:pointer;text-align:right">Count'+sa('count')+'</span>'
    +'<span data-sort="cat" style="cursor:pointer">Category'+sa('cat')+'</span></div>';
  html+=rows.map(r=>{
    const key=r.title.toLowerCase(); const trk=atlasHl.has(key), nav=atlasNav.has(key), arw=atlasArrow.has(key);
    return '<div class="hlrow" data-tag="'+esc(r.title)+'" title="click row = toggle Highlight" style="'+cell+';cursor:pointer;border-bottom:1px solid var(--line)'+((trk||nav||arw)?';background:rgba(60,160,255,.14)':'')+'">'
      +'<span style="font-size:15px">'+(trk?'☑':'☐')+'</span>'
      +'<span class="hlnav" data-tag="'+esc(r.title)+'" title="toggle nav-to (route)" style="font-size:15px;cursor:pointer;color:'+(nav?'#3ddc97':'#4a525c')+'">&#8674;</span>'
      +'<span class="hlarw" data-tag="'+esc(r.title)+'" title="toggle off-screen arrow" style="font-size:15px;cursor:pointer;color:'+(arw?'#e0b341':'#4a525c')+'">➤</span>'
      +'<span title="'+esc(r.desc||r.title)+'">'+esc(r.title)+'</span>'
      +'<span class="amono" style="text-align:right">'+r.count+'</span>'
      +'<span>'+catBadge(r.cat)+'</span></div>';
  }).join('');
  box.innerHTML=html;
  $$('#atlasHlTable [data-sort]').forEach(h=>h.onclick=()=>{ const key=h.dataset.sort; if(atlasHlSort.key===key) atlasHlSort.dir*=-1; else atlasHlSort={key,dir:(key==='count'||key==='trk'||key==='nav'||key==='arw')?-1:1}; renderAtlasHighlight(d); });
  $$('#atlasHlTable .hlnav[data-tag]').forEach(a=>a.onclick=e=>{
    e.stopPropagation(); const key=a.dataset.tag.toLowerCase();
    if(atlasNav.has(key)) atlasNav.delete(key); else atlasNav.add(key);
    renderAtlasHighlight(d); postAtlasHighlight();
  });
  $$('#atlasHlTable .hlarw[data-tag]').forEach(a=>a.onclick=e=>{
    e.stopPropagation(); const key=a.dataset.tag.toLowerCase();
    if(atlasArrow.has(key)) atlasArrow.delete(key); else atlasArrow.add(key);
    renderAtlasHighlight(d); postAtlasHighlight();
  });
  $$('#atlasHlTable .hlrow[data-tag]').forEach(row=>row.onclick=()=>{
    const key=row.dataset.tag.toLowerCase();
    if(atlasHl.has(key)) atlasHl.delete(key); else atlasHl.add(key);
    renderAtlasHighlight(d); postAtlasHighlight();
  });
  updateHlCount();
}
// Active-rule chips: one removable chip per tag that has any toggle on, showing which (✓⇢➤). Click ✕ to drop it.
function updateHlCount(){
  const box=$('#atlasActive'); if(!box) return;
  const keys=new Set([...(atlasHl||[]),...(atlasNav||[]),...(atlasArrow||[])]);
  if(keys.size===0){ box.innerHTML='<span class="hint-row" style="opacity:.6">No active rules &mdash; click a row or a Quick set.</span>'; return; }
  // Recover original-case titles from the data.
  const titleOf={}; (atlasData?atlasFilterRows(atlasData):[]).forEach(r=>titleOf[r.title.toLowerCase()]=r.title);
  const chip=k=>{ const t=titleOf[k]||k; const marks=(atlasHl.has(k)?'<span title="Highlight">&#9745;</span>':'')+(atlasNav.has(k)?'<span style="color:#3ddc97" title="Nav">&#8674;</span>':'')+(atlasArrow.has(k)?'<span style="color:#e0b341" title="Arrow">&#10148;</span>':'');
    return '<span class="achip" data-k="'+esc(k)+'" style="display:inline-flex;align-items:center;gap:5px;padding:3px 7px;margin:0 5px 5px 0;border:1px solid var(--line);border-radius:12px;font-size:12px;background:rgba(60,160,255,.10)">'+marks+'<b>'+esc(t)+'</b><span class="achipx" data-k="'+esc(k)+'" style="cursor:pointer;opacity:.6;font-weight:700">&times;</span></span>'; };
  box.innerHTML=[...keys].sort().map(chip).join('');
  $$('#atlasActive .achipx').forEach(x=>x.onclick=()=>{ const k=x.dataset.k; atlasHl.delete(k); atlasNav.delete(k); atlasArrow.delete(k); renderAtlasHighlight(atlasData); postAtlasHighlight(); });
}
// Push the active rules (original-case) to the overlay.
async function postAtlasHighlight(){
  // Build {tag,color,track,nav,arrow} rules: colour = the row's category colour, so in-game rings match the table.
  const rows=atlasData?atlasFilterRows(atlasData):[];
  const rules=rows.filter(r=>{const k=r.title.toLowerCase(); return atlasHl.has(k)||atlasNav.has(k)||atlasArrow.has(k);})
    .map(r=>{const k=r.title.toLowerCase(); return {tag:r.title, color:(CATCOL[r.cat]||'#3ca0ff'), track:atlasHl.has(k), nav:atlasNav.has(k), arrow:atlasArrow.has(k)};});
  try{ await fetch('/api/atlas-highlight',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({rules})}); }catch(e){}
}
$('#atlasHlClear')?.addEventListener('click',()=>{ atlasHl.clear(); atlasNav.clear(); atlasArrow.clear(); if(atlasData) renderAtlasHighlight(atlasData); postAtlasHighlight(); });
$('#atlasHlFilter')?.addEventListener('input',()=>{ if(atlasData) renderAtlasHighlight(atlasData); });
$('#atlasHlSelOnly')?.addEventListener('click',e=>{ atlasHlSelOnly=!atlasHlSelOnly; e.target.classList.toggle('on',atlasHlSelOnly); if(atlasData) renderAtlasHighlight(atlasData); });
$('#atlasHelp')?.addEventListener('click',()=>{ const b=$('#atlasHelpBox'); if(b) b.hidden=!b.hidden; });
// Group filter chips (All / Kind / Content / Map).
$$('[data-group]').forEach(b=>b.addEventListener('click',()=>{ atlasGroup=b.dataset.group; $$('[data-group]').forEach(x=>x.classList.toggle('on',x===b)); if(atlasData) renderAtlasHighlight(atlasData); }));
// Quick presets: select matching rows and flip the relevant toggles in one click.
const ATLAS_PRESETS={
  citadels:{m:r=>r.cat==='Citadel'||/citadel/i.test(r.title), trk:1,nav:1,arw:1},
  deadly:  {m:r=>/deadly/i.test(r.title),                     trk:1,nav:1,arw:0},
  bosses:  {m:r=>/boss/i.test(r.title),                       trk:1,nav:0,arw:0},
  towers:  {m:r=>r.cat==='Tower'||/tower/i.test(r.title),     trk:1,nav:1,arw:0},
  uniques: {m:r=>r.cat==='Unique'||/unique/i.test(r.title),   trk:1,nav:1,arw:0},
};
$$('#atlasPresets [data-preset]').forEach(b=>b.addEventListener('click',()=>{
  const p=ATLAS_PRESETS[b.dataset.preset]; if(!p||!atlasData) return;
  atlasFilterRows(atlasData).filter(p.m).forEach(r=>{ const k=r.title.toLowerCase(); if(p.trk)atlasHl.add(k); if(p.nav)atlasNav.add(k); if(p.arw)atlasArrow.add(k); });
  renderAtlasHighlight(atlasData); postAtlasHighlight();
}));

// Live-nodes grid: each row is a real atlas node. Click a row to SELECT it → the overlay highlights
// it in-game (projection calibration loop). Selection is the set of element addresses.
function renderAtlasNodes(d, f){
  let list=d.nodeList||[];
  if(f) list=list.filter(n=> (''+n.id).includes(f) || biomeName(n.biome).toLowerCase().includes(f)
      || (n.map||'').toLowerCase().includes(f) || (n.hasContent&&'content'.includes(f))
      || (!n.visited&&'unvisited'.includes(f)) || ('biome '+n.biome).includes(f)
      || (n.tags||[]).some(t=>t.toLowerCase().includes(f)));   // match on map name + content names
  if(list.length===0){ $('#atlasList').innerHTML='<div class="hint-row">No live nodes (open the Atlas in-game, then Refresh).</div>'; return; }
  // Content nodes first (the interesting ones), then by tag count.
  list=list.slice().sort((a,b)=>((b.tags||[]).length)-((a.tags||[]).length));
  const head='<div class="arow ahead nrow"><span>Map</span><span>Content</span><span>Biome</span><span>Pos</span></div>';
  const body=list.slice(0,1200).map(n=>{
    const sel=atlasSel.has(n.el)?' sel':'';
    const hot=((n.map&&atlasHl.has(n.map.toLowerCase()))||(n.tags||[]).some(t=>atlasHl.has(t.toLowerCase())));
    const val=(n.tags&&n.tags.length)?' val':'';
    const content=(n.tags||[]).map(t=>'<span class="ntag tc">'+esc(t)+'</span>').join(' ')||'<span class="hint-row">—</span>';
    return '<div class="arow nrow'+val+sel+(hot?' sel':'')+'" data-el="'+esc(n.el)+'">'
      +'<span title="'+esc(n.map||'')+'">'+esc(n.map||'—')+(n.visited?' <span class="ntag tv">✓</span>':'')+'</span>'
      +'<span>'+content+'</span><span>'+esc(biomeName(n.biome))+'</span>'
      +'<span class="amono">('+n.x+','+n.y+')</span></div>';
  }).join('');
  $('#atlasList').innerHTML=head+body
    +'<div class="hint-row" style="margin-top:10px"><b>Click a node row to highlight it in-game</b> (drives the overlay’s atlas highlight — use it to confirm positions / calibrate). Click again to deselect. Showing '+Math.min(list.length,1200)+' of '+list.length+' nodes.</div>';
  $$('#atlasList .nrow[data-el]').forEach(row=>row.onclick=()=>{
    const el=row.dataset.el;
    if(atlasSel.has(el)) atlasSel.delete(el); else atlasSel.add(el);
    row.classList.toggle('sel',atlasSel.has(el));
    postAtlasSel();
  });
}
async function postAtlasSel(){ try{ await fetch('/api/atlas-select',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({els:[...atlasSel]})}); }catch(e){} }

$('#atlasRefresh')?.addEventListener('click',loadAtlas);
$('#atlasSearch')?.addEventListener('input',()=>{ if(atlasData) renderAtlas(); });
$$('#atlasViewCatalog,#atlasViewRegion,#atlasViewNodes').forEach(b=>b?.addEventListener('click',()=>{
  atlasView=b.dataset.view;
  $$('#atlasViewCatalog,#atlasViewRegion,#atlasViewNodes').forEach(x=>x.classList.toggle('on',x===b));
  renderAtlas();
}));

/* ── left rail ── */
function renderState(){
  const s=state; if(!s) return;
  const hp=Math.max(0,Math.min(100,s.hpPct||0)), mp=Math.max(0,Math.min(100,s.manaPct||0)), es=Math.max(0,Math.min(100,s.esPct||0));
  $('#hpBar').style.width=hp+'%'; $('#mpBar').style.width=mp+'%'; $('#esBar').style.width=es+'%';
  $('#hpNum').textContent=hp.toFixed(0)+'%'; $('#mpNum').textContent=mp.toFixed(0)+'%'; $('#esNum').textContent=es.toFixed(0)+'%';
  const cn=$('#kChar'); if(cn) cn.textContent=s.charName||'—';
  const cl=$('#kLvl'); if(cl) cl.textContent=s.charLevel?String(s.charLevel):'—';
  const areaName=(s.areaName&&s.areaName!==s.areaCode)?s.areaName:'';
  $('#kAreaName').textContent=areaName||s.areaCode||'—';
  $('#kArea').textContent=s.areaCode||'—';
  const act=s.areaAct||0;
  $('#kAlvl').textContent=(act?'Act '+act+' · ':'')+(s.areaLevel?('lvl '+s.areaLevel):'—');
  $('#kMap').textContent=s.mapVisible?'yes':'no';
  $('#kFlask').textContent=(s.autoFlask?'on':'off')+(s.flask?' · '+s.flask:'');
  const fs=$('#flaskState'); if(fs) fs.textContent=(s.autoFlask?'ON':'OFF')+(s.flask?' · '+s.flask:'');
  $('#cEnt').textContent=s.entityCount||0;
  $('#cPoi').textContent=s.poiCount||0;
  $('#cMon').textContent=(s.counts&&s.counts.Monster)||0;
  $('#cLm').textContent=s.landmarkCount||0;
  $('#areaChip').innerHTML = (areaName||s.areaCode||'—') + ' <b>·</b> ' + (s.inGame?'in game':'town/menu');

  // Runeshape monoliths (from /state): each monolith's value-tier header (best ex · anchor · N holes)
  // with its priced reward rows. Sorted server-side by value; hidden when the area has none.
  const mc=$('#monoCard'), ml=$('#monoList');
  const monos=(s.monoliths||[]).slice().sort((a,b)=>(b.bestEx||0)-(a.bestEx||0));
  if(monos.length){
    mc.hidden=false;
    ml.innerHTML = monos.map(m=>{
      const tier = (m.bestEx||0)>=30 ? '#66e066' : (m.bestEx||0)>=18 ? '#e6c84d' : '#cfcfcf';
      const hdr = (m.bestEx>0?('<b style="color:'+tier+'">'+Math.round(m.bestEx)+' ex</b> · '):'')
                + esc(m.anchor||'?') + ' · ' + (m.holes||0) + 'h' + (m.collected?' · <span style="opacity:.6">collected</span>':'');
      const rows=(m.rewards||[]).filter(r=>r.ex>0).slice(0,6)
        .map(r=>'<div style="display:flex;justify-content:space-between;gap:8px"><span>'+esc(r.name)+(r.count>1?(' ×'+r.count):'')+'</span><span style="opacity:.85">'+Math.round(r.ex)+' ex</span></div>').join('');
      return '<div style="margin:0 0 9px"><div style="margin-bottom:2px">'+hdr+'</div>'
           + '<div style="font-size:12px;opacity:.9;padding-left:8px">'+(rows||'<span style="opacity:.6">no priced rewards</span>')+'</div></div>';
    }).join('');
  } else { mc.hidden=true; ml.innerHTML=''; }

  // Zone leveling notes (from /api/zone): title + note text, hidden when there's nothing to show.
  const zn=$('#zoneNotes');
  if(zone && (zone.notes||'').trim()){
    zn.hidden=false;
    zn.innerHTML='<div class="zt">'+esc(zone.title||zone.name||'')+'</div>'+esc(zone.notes);
  } else { zn.hidden=true; }
}

// Update banner: show a download link if a newer version exists on GitHub (best-effort).
async function checkVersion(){
  try{
    const v=await getJSON('/api/version');
    if(v && v.updateAvailable){
      const b=$('#updateBanner'); if(!b) return;
      const m=$('#updateMsg'); if(m) m.textContent=' — '+(v.latest||'')+' (you have v'+(v.current||'?')+')';
      b.href=v.url||'#'; b.hidden=false; b.style.display='flex';
    }
  }catch(e){}
}

wireSettings(); wireHpBars(); wireTerrain(); wireGround(); wireHover(); wireMono(); wireExchange();
loadIcons().then(()=>{ loadSettings(); loadFilters(); }); // Rules is the default tab
tick(); setInterval(tick, 1000);
checkVersion();
</script>
</body>
</html>
""";
}
