// Generated from WebUi.html and INI/Language.ini. Do not edit.
#pragma once
#include <Arduino.h>
static const char WEB_PAGE[] PROGMEM = R"WEBRESOURCE(<!doctype html>
<html lang="de"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title></title><style>
:root{font:16px system-ui,sans-serif;color:#e5edf6;background:#101924;color-scheme:dark}body{max-width:1400px;margin:auto;padding:16px}h1{font-size:1.6rem}button,select,input{font:inherit;padding:9px;border:1px solid #71859c;border-radius:6px;background:#23364b;color:inherit}button{cursor:pointer}button:disabled{opacity:.5;cursor:default}input{width:7em}a{color:#8ac9ff}#charts{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,480px),1fr));gap:16px}.chart,section{background:#192838;border-radius:10px;padding:12px;margin:12px 0}.chart h2{margin:0;font-size:1.1rem}canvas{width:100%;height:230px;display:block}.toolbar{display:flex;flex-wrap:wrap;gap:10px;align-items:center}.toolbar>*{max-width:100%}.status{line-height:1.7;overflow-wrap:anywhere}#error{color:#ffb7a9;white-space:pre-wrap}table{width:100%;border-collapse:collapse;font-size:.9rem}td,th{text-align:left;padding:9px 5px;border-bottom:1px solid #405267;overflow-wrap:anywhere}table button{padding:5px}#legend span{margin-right:20px}.x{color:#ff8c83}.y{color:#79e0a1}.z{color:#7fbaff}label{display:inline-flex;flex-wrap:wrap;gap:8px;align-items:center}#files{overflow-x:auto}[hidden]{display:none!important}.hint{color:#b4c6d9}
</style></head><body>
<main id="statusPage" hidden>
<h1 data-i18n="title"></h1>
<p><a id="browser" href="http://192.168.4.1/" target="_blank" rel="noopener" data-i18n="browser_link"></a></p>
<p class="hint" data-i18n="browser_hint"></p>
<section class="status"><div id="clock"></div><div id="sd"></div><div id="state"></div><div id="loss"></div><div id="error" role="alert"></div></section>
<p><a id="measurementsLink" href="/" data-i18n="measurements_link"></a></p>
</main>
<main id="measurementPage" hidden>
<div class="toolbar">
<button id="start" data-i18n="start"></button><button id="stop" data-i18n="stop"></button>
<button id="pause" data-i18n="pause"></button><button id="time" data-i18n="sync"></button>
<button id="manage" data-i18n="files"></button><button id="mount" data-i18n="mount"></button>
<a id="statusLink" href="/status" data-i18n="status_link"></a>
</div>
<div id="measurementError" class="hint" role="alert"></div>
<section class="toolbar">
<label><span data-i18n="window"></span><select id="window"></select></label>
<label><input id="auto" type="checkbox" checked><span data-i18n="auto_scale"></span></label>
<label><span data-i18n="limit"></span><input id="limit" type="number" value="20" min="0.01" max="100000" step="1" disabled></label>
<div id="legend"><span class="x" data-i18n="axis_x"></span><span class="y" data-i18n="axis_y"></span><span class="z" data-i18n="axis_z"></span></div>
</section>
<div id="charts"></div>
<section id="files" hidden><h2 data-i18n="files"></h2><button id="refresh" data-i18n="refresh"></button>
<table><thead><tr><th data-i18n="file_name"></th><th data-i18n="file_date"></th><th data-i18n="file_size"></th><th data-i18n="file_actions"></th></tr></thead><tbody id="fileRows"></tbody></table>
<button id="previous" data-i18n="previous"></button><button id="next" data-i18n="next"></button></section>
</main>
<script>
'use strict';
const L={"status_link":"Status und Informationen","measurements_link":"Zur Messwertoberfläche","locale":"de","title":"Accelerometer – autarker Datenlogger","browser_link":"Messwertoberfläche im normalen Browser öffnen","browser_hint":"Falls das WLAN-Fenster geöffnet bleibt: http://192.168.4.1 in Safari oder einem anderen Browser eingeben. iPadOS erlaubt kein zuverlässiges Erzwingen von Safari.","start":"Aufzeichnung starten","stop":"Aufzeichnung stoppen","pause":"Live-Anzeige pausieren","resume":"Live-Anzeige fortsetzen","sync":"Zeit vom iPad übernehmen","files":"Dateiverwaltung","mount":"SD-Karte erneut erkennen","window":"Sichtbarer Zeitbereich","seconds":"{seconds} Sekunden","auto_scale":"Y-Achse automatisch","limit":"Y-Achse ± (m/s²)","axis_x":"X","axis_y":"Y","axis_z":"Z","sensor_vl":"Vorne links (VL)","sensor_vr":"Vorne rechts (VR)","sensor_hl":"Hinten links (HL)","sensor_hr":"Hinten rechts (HR)","unit":"m/s²","seconds_ago":"−{seconds} s","now":"jetzt","refresh":"Aktualisieren","file_name":"Datei","file_date":"Aufzeichnungsbeginn (lokal)","file_size":"Größe","file_actions":"Aktionen","previous":"Vorherige Seite","next":"Nächste Seite","bytes":"{value} MiB","storage":"SD: {status} · Belegt: {used} · Frei: {free} · Gesamt: {total}","state":"Aufnahme: {state} {path} · Sensormaske (HR HL VR VL): {sensors}","loss":"Verlorene Sensorabtastungen: {lost} · Abtastungen mit FIFO-Überlaufmarkierung: {fifo} · Lücken der Live-Übertragung: {live}","clock":"ESP32-Systemzeit (lokal): {time}","unsynced":"Zeit nicht synchronisiert","sd_missing":"Keine SD-Karte erkannt","sd_fat32":"FAT32 erforderlich – Karte am PC formatieren","sd_error":"SD-Kartenfehler – Karte und Anschluss prüfen","sd_full":"SD-Karte voll","sd_ready":"SD-Karte bereit","idle":"Gestoppt","recording":"Aufzeichnung läuft","record_error":"Aufzeichnung fehlgeschlagen – SD-Karte prüfen","record_full":"Aufzeichnung beendet – SD-Karte voll","sensors_missing":"Für die Aufnahme müssen alle vier Sensoren erkannt werden","busy":"Gerät beschäftigt – bitte erneut versuchen","invalid_file":"Ungültige oder nicht vorhandene Datei","active_file":"Datei wird gerade verwendet","invalid_request":"Ungültige Anfrage","usb_active":"USB-Anwendung verbunden – Webbetrieb deaktiviert","invalid_time":"Ungültige Zeitangabe","delete_error":"Datei konnte nicht gelöscht werden","request_error":"Anfrage fehlgeschlagen","external_error":"Anfrage fehlgeschlagen: {error}","download":"Herunterladen","delete":"Löschen","confirm_delete":"Datei „{name}“ endgültig löschen?"};
const t=(key,args={})=>Object.entries(args).reduce((s,[k,v])=>s.split('{'+k+'}').join(String(v)),L[key]||key);
const $=id=>document.getElementById(id);
const isStatusPage=window.location.pathname==='/status';
$('statusPage').hidden=!isStatusPage;$('measurementPage').hidden=isStatusPage;
document.title=t('title'); document.documentElement.lang=t('locale');
document.querySelectorAll('[data-i18n]').forEach(e=>e.textContent=t(e.dataset.i18n));
for(const seconds of [1,5,10,30,60]){const o=new Option(t('seconds',{seconds}),String(seconds));$('window').add(o)}$('window').value='10';
const histories=[[],[],[],[]],charts=[],colors=['#ff8c83','#79e0a1','#7fbaff'];
for(const [i,key] of ['sensor_vl','sensor_vr','sensor_hl','sensor_hr'].entries()){
 const box=document.createElement('section');box.className='chart';const title=document.createElement('h2');title.textContent=t(key);box.append(title);
 const canvas=document.createElement('canvas');canvas.setAttribute('aria-label',t(key));box.append(canvas);$('charts').append(box);charts.push(canvas);
}
let after=0,paused=false,liveGaps=0,latest=0,clockMs=0,clockAt=0,clockSynced=false,attemptedSync=false,offset=0,nextOffset=0;
const bytes=n=>t('bytes',{value:(Number(n)/1048576).toLocaleString(undefined,{maximumFractionDigits:1})});
async function api(path,post=false){
 const r=await fetch(path,{method:post?'POST':'GET',headers:post?{'X-Accelerometer':'1'}:{},cache:'no-store'});
 const data=await r.json();if(!r.ok){const e=Error(L[data.error]?t(data.error):t('request_error'));e.localized=true;throw e}return data;
}
function showError(e){const text=e.localized?e.message:t('external_error',{error:e.message||String(e)});$('error').textContent=text;$('measurementError').textContent=text}
async function command(action,extra=''){await api('/api/command?do='+action+extra,true)}
function action(id,fn){$(id).onclick=async()=>{try{$('error').textContent='';$('measurementError').textContent='';await fn()}catch(e){showError(e)}}}
action('start',()=>command('start'));action('stop',()=>command('stop'));action('mount',()=>command('mount'));
action('time',()=>command('time','&ms='+Date.now()));
action('manage',async()=>{$('files').hidden=!$('files').hidden;if(!$('files').hidden)await loadFiles(0)});
action('refresh',()=>loadFiles(offset));action('previous',()=>loadFiles(Math.max(0,offset-32)));action('next',()=>loadFiles(nextOffset));
$('pause').onclick=()=>{paused=!paused;$('pause').textContent=t(paused?'resume':'pause');if(!paused)draw()};
$('auto').onchange=()=>{$('limit').disabled=$('auto').checked;draw()};$('limit').onchange=draw;$('window').onchange=draw;
function draw(){
 if(paused||isStatusPage)return;
 const span=Number($('window').value)*1e6,end=latest,start=end-span;
 charts.forEach((canvas,s)=>{
  const ratio=window.devicePixelRatio||1,w=canvas.clientWidth,h=230;canvas.width=Math.round(w*ratio);canvas.height=Math.round(h*ratio);
  const c=canvas.getContext('2d');c.scale(ratio,ratio);const left=56,right=w-12,top=16,bottom=h-28;
  let bound=Number($('limit').value);if(!Number.isFinite(bound)||bound<=0)bound=20;
  const data=histories[s];if($('auto').checked){bound=1;for(const p of data)if(p[2]>=start)for(let a=3;a<6;a++)bound=Math.max(bound,Math.abs(p[a]*0.038245935));bound*=1.1}
  c.font='12px system-ui';c.fillStyle='#b4c6d9';c.strokeStyle='#405267';
  for(let i=0;i<5;i++){const y=top+(bottom-top)*i/4;c.beginPath();c.moveTo(left,y);c.lineTo(right,y);c.stroke();c.fillText((bound*(1-i/2)).toFixed(1),0,y+4)}
  c.textAlign='right';c.fillText(t('unit'),right,10);c.textAlign='left';c.fillText(t('seconds_ago',{seconds:$('window').value}),left,h-8);c.textAlign='right';c.fillText(t('now'),right,h-8);c.textAlign='left';
  for(let a=0;a<3;a++){
   c.beginPath();c.strokeStyle=colors[a];let previous=0;
   for(const p of data){if(p[2]<start)continue;const x=left+(p[2]-start)/span*(right-left),y=top+(bound-p[a+3]*0.038245935)/(2*bound)*(bottom-top);
    if(!previous||p[2]-previous>20000)c.moveTo(x,Math.max(top,Math.min(bottom,y)));else c.lineTo(x,Math.max(top,Math.min(bottom,y)));previous=p[2];}
   c.stroke();
  }
 });
}
new ResizeObserver(draw).observe($('charts'));
async function pollLive(){
 try{
  const data=await api('/api/live?after='+after);after=data.next;if(data.gap)++liveGaps;
  for(const p of data.samples){histories[p[1]].push(p);latest=Math.max(latest,p[2])}
  for(const data of histories){let n=0;while(n<data.length&&data[n][2]<latest-60e6)++n;if(n)data.splice(0,n);if(data.length>12500)data.splice(0,data.length-12500)}draw();
 }catch(e){showError(e)}finally{setTimeout(pollLive,100)}
}
async function pollStatus(){
 try{
  const s=await api('/api/status');clockMs=s.unix_ms;clockAt=performance.now();clockSynced=s.synced;
  $('sd').textContent=t('storage',{status:t(s.sd),used:bytes(s.used),free:bytes(Math.max(0,s.total-s.used)),total:bytes(s.total)});
  $('state').textContent=t('state',{state:t(s.state),path:s.path,sensors:s.sensors.toString(2).padStart(4,'0')});
  $('loss').textContent=t('loss',{lost:s.lost,fifo:s.fifo,live:liveGaps});
  $('start').disabled=s.recording||s.sd!=='sd_ready'||s.sensors!==15;$('stop').disabled=!s.recording;
  if(!s.synced&&!attemptedSync){attemptedSync=true;await command('time','&if_unsynced=1&ms='+Date.now())}
 }catch(e){showError(e)}finally{setTimeout(pollStatus,1000)}
}
setInterval(()=>{$('clock').textContent=clockSynced?t('clock',{time:new Date(clockMs+performance.now()-clockAt).toLocaleString()}):t('unsynced')},250);
function recordingDate(file){
 if(file.name.startsWith('unsynced_'))return t('unsynced');
 const parts=file.name.match(/^(\d{4})-(\d{2})-(\d{2})_(\d{2})-(\d{2})-(\d{2})(?=_|\.csv$)/);
 const ms=parts?Date.UTC(Number(parts[1]),Number(parts[2])-1,Number(parts[3]),Number(parts[4]),Number(parts[5]),Number(parts[6])):file.unix_s*1000;
 return new Date(ms).toLocaleString();
}
async function loadFiles(page){
 const data=await api('/api/files?offset='+page);offset=page;nextOffset=data.next;$('fileRows').replaceChildren();
 for(const f of data.files){
  const row=document.createElement('tr');for(const text of [f.name,recordingDate(f),bytes(f.size)]){const cell=document.createElement('td');cell.textContent=text;row.append(cell)}
  const cell=document.createElement('td'),link=document.createElement('a');link.textContent=t('download');link.href='/api/download?name='+encodeURIComponent(f.name);link.download=f.name;
  if(!f.active)cell.append(link);else cell.textContent=t('active_file');
  const button=document.createElement('button');button.textContent=t('delete');button.disabled=f.active;button.onclick=async()=>{if(!confirm(t('confirm_delete',{name:f.name})))return;try{await command('delete','&name='+encodeURIComponent(f.name));await loadFiles(page)}catch(e){showError(e)}};cell.append(' ',button);row.append(cell);$('fileRows').append(row);
 }
 $('previous').disabled=offset===0;$('next').disabled=!nextOffset;
}
if(!isStatusPage)pollLive();pollStatus();
</script></body></html>
)WEBRESOURCE";
