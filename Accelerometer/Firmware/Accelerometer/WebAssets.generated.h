// Generated from WebUi.html and INI/Language.ini. Do not edit.
#pragma once
#include <Arduino.h>
static const char WEB_PAGE[] PROGMEM = R"WEBRESOURCE(<!doctype html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title></title><style>
:root{font:16px system-ui,sans-serif;color:#e5edf6;background:#101924;color-scheme:dark}body{max-width:1400px;margin:auto;padding:16px}h1{font-size:1.6rem}button,select,input{font:inherit;padding:9px;border:1px solid #71859c;border-radius:6px;background:#23364b;color:inherit}button{cursor:pointer}button:disabled{opacity:.5;cursor:default}input{width:7em}input[type=checkbox],input[type=radio]{width:auto;margin:0;padding:0;flex:none}a{color:#8ac9ff}#charts{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,480px),1fr));gap:16px}.chart,section{background:#192838;border-radius:10px;padding:12px;margin:12px 0}.chart h2{margin:0;font-size:1.1rem}canvas{width:100%;height:230px;display:block}.toolbar{display:flex;flex-wrap:wrap;gap:10px;align-items:center}.toolbar>*{max-width:100%}.status{line-height:1.7;overflow-wrap:anywhere}#error{color:#ffb7a9;white-space:pre-wrap}table{width:100%;border-collapse:collapse;font-size:.9rem}td,th{text-align:left;padding:9px 5px;border-bottom:1px solid #405267;overflow-wrap:anywhere}table button{padding:5px}#legend span{margin-right:20px}.x{color:#ff8c83}.y{color:#79e0a1}.z{color:#7fbaff}label{display:inline-flex;flex-wrap:wrap;gap:8px;align-items:center}fieldset{margin:0;padding:4px 8px;border:1px solid #405267;border-radius:6px}legend{padding:0 4px}#files{overflow-x:auto}[hidden]{display:none!important}.hint{color:#b4c6d9}.usage-row{display:grid;grid-template-columns:minmax(12em,auto) 7em minmax(8em,1fr);align-items:center;gap:12px;margin:10px 0}.usage-row output{text-align:right;font-variant-numeric:tabular-nums}.usage-row progress{width:100%;height:18px;accent-color:#7fbaff}.usage-row progress[data-available="false"]{opacity:.35}@media(max-width:600px){.usage-row{grid-template-columns:1fr auto}.usage-row progress{grid-column:1/-1}}
</style></head><body>
<main id="statusPage" hidden>
<h1 data-i18n="title"></h1>
<section id="systemUsage" aria-labelledby="systemUsageTitle">
<h2 id="systemUsageTitle" data-i18n="system_usage"></h2>
<div class="usage-row"><label id="cpu0Label" for="cpu0Bar" data-i18n="cpu_core_zero"></label><output id="cpu0Value" for="cpu0Bar"></output><progress id="cpu0Bar" max="100" value="0" aria-labelledby="cpu0Label"></progress></div>
<div class="usage-row"><label id="cpu1Label" for="cpu1Bar" data-i18n="cpu_core_one"></label><output id="cpu1Value" for="cpu1Bar"></output><progress id="cpu1Bar" max="100" value="0" aria-labelledby="cpu1Label"></progress></div>
<div class="usage-row"><label id="ramLabel" for="ramBar" data-i18n="ram_used"></label><output id="ramValue" for="ramBar"></output><progress id="ramBar" max="100" value="0" aria-labelledby="ramLabel"></progress></div>
<div class="usage-row"><label id="psramLabel" for="psramBar" data-i18n="psram_used"></label><output id="psramValue" for="psramBar"></output><progress id="psramBar" max="100" value="0" aria-labelledby="psramLabel"></progress></div>
<p class="hint" data-i18n="usage_hint"></p>
</section>
<section class="status"><div id="clock"></div><div id="sd"></div><div id="sdDiagnostics" class="hint"></div><div id="sensorStatus" role="status"></div><div id="loss"></div><div id="error" role="alert"></div></section>
<section>
<div class="toolbar"><label><span data-i18n="wifi_mode"></span><select id="wifiMode"><option value="ap" data-i18n="wifi_ap"></option><option value="client" data-i18n="wifi_client"></option></select></label>
<div id="wifiClientFields" class="toolbar" hidden>
<label><span data-i18n="wifi_ssid"></span><select id="wifiSsid" style="max-width:22em"></select></label>
<button id="wifiScan" data-i18n="wifi_scan"></button>
<label><span data-i18n="wifi_password"></span><input id="wifiPassword" type="password" autocomplete="new-password" maxlength="63" style="width:14em"></label>
</div><button id="wifiApply" data-i18n="wifi_apply" disabled></button></div>
<p id="wifiState" class="status" role="status"></p>
<p id="wifiError" role="alert" style="color:#ffb7a9;white-space:pre-wrap"></p>
<p class="hint" data-i18n="wifi_hint"></p>
</section>
<section>
<div class="toolbar"><label><span data-i18n="filter_cutoff"></span><input id="filterCutoff" type="number" min="1" max="399" step="1" value="1"></label>
<button id="saveFilter" data-i18n="filter_save" disabled></button></div>
<p class="hint" data-i18n="filter_hint"></p>
<p id="filterStatus" class="hint" role="status"></p>
<p id="samplePeriod" class="status" role="status"></p>
<div class="toolbar"><label><span data-i18n="record_interval"></span><input id="recordInterval" type="number" min="1" max="1000" step="1" value="3"></label>
<button id="saveRecordInterval" data-i18n="record_interval_save" disabled></button></div>
<p id="recordIntervalPeriod" class="status" role="status"></p>
<p class="hint" data-i18n="record_interval_hint"></p>
<p id="recordIntervalStatus" class="hint" role="status"></p>
</section>
<div class="toolbar"><button id="detectAccelerometers" data-i18n="detect_accelerometers" disabled></button>
<button id="mount" data-i18n="mount" disabled></button><button id="time" data-i18n="sync"></button></div>
<p><a id="measurementsLink" href="/" data-i18n="measurements_link"></a></p>
</main>
<main id="measurementPage" hidden>
<div id="measurementClock" class="status" data-i18n="unsynced"></div>
<div class="toolbar">
<button id="start" data-i18n="start" disabled></button><button id="stop" data-i18n="stop" disabled></button>
<button id="pause" data-i18n="pause" disabled></button>
<button id="manage" data-i18n="files" disabled></button>
<button id="statusLink" type="button" data-i18n="status_link"></button>
</div>
<section class="toolbar">
<label><span data-i18n="window"></span><select id="window"></select></label>
<label><input id="auto" type="checkbox" checked><span data-i18n="auto_scale"></span></label>
<label><span id="limitLabel" data-i18n="limit_acceleration"></span><input id="limit" type="number" value="20" min="0.01" max="100000" step="1" disabled></label>
<fieldset><legend data-i18n="chart_type"></legend>
<label><input id="accelerationMode" name="chartMode" type="radio" value="0" checked><span data-i18n="acceleration"></span></label>
<label><input id="angleMode" name="chartMode" type="radio" value="1"><span data-i18n="angles"></span></label>
</fieldset>
<div id="legend">
<label class="x"><input id="axisX" type="checkbox" checked><span data-i18n="axis_x"></span></label>
<label class="y"><input id="axisY" type="checkbox" checked><span data-i18n="axis_y"></span></label>
<label class="z"><input id="axisZ" type="checkbox" checked><span data-i18n="axis_z"></span></label>
</div>
</section>
<div id="charts"></div>
</main>
<main id="filesPage" hidden>
<div class="toolbar"><button id="filesBack" data-i18n="back"></button><h1 data-i18n="files"></h1></div>
<div id="filesError" class="hint" role="alert"></div>
<section id="files"><div class="toolbar"><label><span data-i18n="file_folder"></span><select id="fileFolder"><option value="recordings" data-i18n="recordings_folder"></option><option value="logs" data-i18n="logs_folder"></option></select></label><button id="refresh" data-i18n="refresh"></button></div>
<div class="toolbar"><button id="downloadSelected" data-i18n="download_selected" disabled></button><button id="deleteSelected" data-i18n="delete_selected" disabled></button><span id="selectionCount" role="status"></span></div>
<p class="hint" data-i18n="download_archive_hint"></p>
<p id="fileStatus" class="hint" role="status"></p>
<table><thead><tr><th><label><input id="selectAll" type="checkbox"><span data-i18n="select_page"></span></label></th><th data-i18n="file_name"></th><th data-i18n="file_date"></th><th data-i18n="file_size"></th><th data-i18n="file_actions"></th></tr></thead><tbody id="fileRows"></tbody></table>
<button id="previous" data-i18n="previous"></button><button id="next" data-i18n="next"></button></section>
<form id="downloadSelectionForm" action="/api/download" method="post" enctype="text/plain" target="downloadFrame"><input id="downloadNames" name="files" type="hidden"></form>
<iframe id="downloadFrame" name="downloadFrame" hidden></iframe>
</main>
<div id="deleteDialog" role="dialog" aria-modal="true" aria-labelledby="deleteQuestion" hidden style="position:fixed;inset:0;z-index:10;background:#000b;display:grid;place-items:center;padding:16px">
<section style="max-width:40em;max-height:85vh;overflow:auto"><p id="deleteQuestion" style="white-space:pre-wrap;overflow-wrap:anywhere"></p><div class="toolbar"><button id="cancelDeletion" data-i18n="cancel_delete"></button><button id="confirmDeletion" data-i18n="delete"></button></div></section>
</div>
<script>
'use strict';
const L={"adxl_port_status":"{port}: ADXL {status}","adxl_detected":"detected","adxl_not_detected":"not detected","sd_spi_error":"SD SPI initialization failed. Detect the SD card again.","sd_mount_error":"SD card could not be mounted. Check the detection details and retry.","sd_filesystem_error":"SD filesystem information could not be read. Check the detection details.","sd_probe_error":"SD card sector read failed. Detect the SD card again.","sd_diagnostics":"SD check: {attempts} attempt(s) | SPI: {clock} MHz | Stage: {stage} | FatFs result: {result}","sd_not_checked":"Not checked","sd_stage_spi":"SPI initialization","sd_stage_mount":"Card mount","sd_stage_card":"Card identification","sd_stage_filesystem":"Filesystem check","sd_stage_probe":"Sector read","sd_stage_directory":"Recordings folder","sd_stage_ready":"Ready","system_usage":"CPU and memory","cpu_core_zero":"CPU load – Core 0","cpu_core_one":"CPU load – Core 1","ram_used":"Used RAM (internal heap)","psram_used":"Used PSRAM","usage_percent":"{value} %","usage_unavailable":"Unavailable","usage_hint":"Updated every second. CPU load is measured over the latest sampling interval. Memory percentages refer to allocatable heap memory; static allocations are not included.","live_invalid":"Invalid live measurement data received.","cancel_delete":"Cancel","back":"Back","file_folder":"Folder","recordings_folder":"Measurements","logs_folder":"Runtime logs","checking_status":"Checking device status – please wait","start_blocked":"Cannot record: {reason}","files_loading":"Loading files…","files_empty":"No files on this page.","port_title":"Port {number}","sd_mounting":"Detecting SD card – please wait","status_link":"Status and information","measurements_link":"Back to measurements","filter_cutoff":"Gravity low-pass cutoff (Hz)","filter_save":"Save filter","filter_hint":"Gravity estimate: 1–399 Hz, default 1 Hz. Keep sensors still for the first second after startup or detection. Sustained acceleration can affect the estimated tilt. Changes are disabled during recording.","filter_saved":"Filter setting saved.","record_interval":"Store every x-th sample","record_interval_save":"Save interval","record_interval_saved":"Recording interval saved.","record_interval_hint":"Choose an interval from 1 to 1000 samples for SD recording and USB output to the C# app. New settings default to 3; saved intervals are retained. Gravity estimation and web live data stay at 800 Hz. Changes are disabled during recording.","sample_period":"ADXL sampling period: {period} ms ({rate} Hz)","record_interval_period":"SD recording and USB output period: {period} ms ({rate} Hz)","detect_accelerometers":"Detect Accelerometer","detecting_accelerometers":"Detecting accelerometers…","locale":"en","title":"Accelerometer – standalone data logger","start":"Start recording","stop":"Stop recording","pause":"Pause live display","resume":"Resume live display","sync":"Take Over Browser Time","files":"File management","mount":"Detect SD card again","window":"Visible time range","seconds":"{seconds} seconds","auto_scale":"Automatic Y-axis","chart_type":"Chart values","acceleration":"Acceleration","angles":"Angles","limit_acceleration":"Y-axis ± (m/s²)","limit_angle":"Y-axis ± (°)","axis_x":"X","axis_y":"Y","axis_z":"Z","sensor_vl":"Front left (VL)","sensor_vr":"Front right (VR)","sensor_hl":"Rear left (HL)","sensor_hr":"Rear right (HR)","unit":"m/s²","angle_unit":"°","seconds_ago":"−{seconds} s","now":"now","refresh":"Refresh","file_name":"File","file_date":"Date (local)","file_size":"Size","file_actions":"Actions","previous":"Previous page","next":"Next page","bytes":"{value} MiB","storage":"SD: {status} · Used: {used} · Free: {free} · Total: {total}","state":"Recording: {state} {path}: {sensors}","loss":"Lost sensor samples: {lost} · Samples flagged for FIFO overflow: {fifo} · Live transmission gaps: {live}","clock":"ESP32 system time (local): {time}","clock_unavailable":"ESP32 time unavailable – no current response from device","unsynced":"Time not synchronized","sd_missing":"No SD card detected","sd_fat32":"FAT32 required – format the card on a PC","sd_error":"SD card error – check the card and connection","sd_full":"SD card full","sd_ready":"SD card ready","idle":"Stopped","recording":"Recording in progress","record_error":"Recording failed – check the SD card","record_full":"Recording stopped – SD card full","sensors_missing":"At least one sensor must be detected to record – any port can be used","busy":"Device busy – please try again","invalid_file":"Invalid or missing file","active_file":"File is currently in use","invalid_request":"Invalid request","usb_active":"USB application connected – web operation disabled","invalid_time":"Invalid time","delete_error":"Could not delete file","request_error":"Request failed","external_error":"Request failed: {error}","download":"Download","delete":"Delete","confirm_delete":"Permanently delete file \"{name}\"?","select_page":"Select files on this page","select_file":"Select {name}","selected_files":"{count} file(s) selected","download_selected":"Download selected","delete_selected":"Delete selected","confirm_delete_selected":"Permanently delete {count} selected files? {names}","deleting_files":"Deleting selected files…","delete_summary":"Deleted: {deleted}. Failed: {failed}.","download_archive":"Archive download requested. Check your browser downloads.","archive_error":"Archive download failed","download_archive_hint":"Selected files are downloaded together as a TAR archive.","wifi_mode":"Wi-Fi mode","wifi_ap":"Access Point","wifi_client":"Client","wifi_ssid":"SSID","wifi_password":"Password","wifi_scan":"Scan networks","wifi_scanning":"Scanning networks...","wifi_connect":"Connect","wifi_apply":"Apply Access Point","wifi_switching":"Applying Wi-Fi settings...","wifi_connecting":"Connecting to Wi-Fi (up to 20 seconds)...","wifi_connected":"Connected to {ssid}. Open http://{ip}/ on the same network. The Access Point closes after 10 seconds.","wifi_ap_active":"Access Point active: Accelerometer / http://192.168.4.1/","wifi_hint":"Select Client, scan and choose an SSID, enter its password (leave empty for an open network), then select Connect. Enter the password for every connection attempt. Settings are saved on the ESP32. Press and release BOOT to restore Access Point mode and restart.","wifi_unreachable":"Wi-Fi is changing or unavailable. For Client mode, join the selected network and open the device IP address. If connecting fails, reconnect to Accelerometer and open http://192.168.4.1/status to see the error.","wifi_connect_error":"Connection failed or was lost. Access Point mode has been restored. Check the SSID and password and try again.","wifi_save_error":"Wi-Fi settings could not be saved on the ESP32.","wifi_settings_error":"Saved Wi-Fi settings could not be loaded. Access Point mode is active.","wifi_scan_error":"Available Wi-Fi networks could not be scanned. Please try again.","wifi_ap_error":"The Wi-Fi Access Point could not be started."};
const t=(key,args={})=>Object.entries(args).reduce((s,[k,v])=>s.split('{'+k+'}').join(String(v)),L[key]||key);
const $=id=>document.getElementById(id);
const isStatusPage=window.location.pathname==='/status';
const isFilesPage=window.location.pathname==='/files',isMeasurementPage=!isStatusPage&&!isFilesPage;
$('statusPage').hidden=!isStatusPage;$('measurementPage').hidden=!isMeasurementPage;$('filesPage').hidden=!isFilesPage;
document.title=t(isFilesPage?'files':'title'); document.documentElement.lang=t('locale');
document.querySelectorAll('[data-i18n]').forEach(e=>e.textContent=t(e.dataset.i18n));
for(const seconds of [1,5,10,30,60]){const o=new Option(t('seconds',{seconds}),String(seconds));$('window').add(o)}$('window').value='10';
const histories=[[],[],[],[]],charts=[],colors=['#ff8c83','#79e0a1','#7fbaff'];
let sensorMask=0,showAngles=false,liveBreakMask=0;
for(let i=0;isMeasurementPage&&i<4;i++){
 const name=t('port_title',{number:i+1});
 const box=document.createElement('section');box.className='chart';const title=document.createElement('h2');title.textContent=name;box.append(title);
 const canvas=document.createElement('canvas');canvas.setAttribute('aria-label',name);box.append(canvas);$('charts').append(box);charts.push(canvas);
}
let after=0,liveBoot=null,paused=false,liveGaps=0,latest=0,clockMs=0,clockAt=null,clockSynced=false,attemptedSync=false,offset=0,nextOffset=0,fileFolder='recordings';
const clockMaxAgeMs=3000;
let settingsLoaded=false,settingsTimer=null,settingsSaving=false,settingsSavePending=false;
let filterLoaded=false,filterSaving=false,filterRecording=false,filterReady=false,filterSavedHz=null;
let intervalSaving=false,intervalSavedSamples=null;
let sampleRateHz=null,usageExpires=null;
const selected=new Set(),fileChecks=new Map();let fileBusy=false,fileLoading=false;
const bytes=n=>t('bytes',{value:(Number(n)/1048576).toLocaleString(t('locale'),{maximumFractionDigits:1})});
async function api(path,post=false,body=undefined){
 const r=await fetch(path,{method:post?'POST':'GET',headers:post?{'X-Accelerometer':'1',...(body===undefined?{}:{'Content-Type':'application/x-www-form-urlencoded'})}:{},body,cache:'no-store'});
 const data=await r.json();if(!r.ok){const e=Error(L[data.error]?t(data.error):t('request_error'));e.localized=true;throw e}return data;
}
function showError(e){const text=e.localized?e.message:t('external_error',{error:e.message||String(e)});$('error').textContent=text;$('filesError').textContent=text}
function showWifiError(e){$('wifiError').textContent=e.localized?e.message:t('external_error',{error:e.message||String(e)})}
async function command(action,extra=''){await api('/api/command?do='+action+extra,true)}
function renderFilterControls(){
 const raw=$('filterCutoff').value,value=Number(raw);
 const valid=/^(0|[1-9]\d*)$/.test(raw)&&Number.isInteger(value)&&value>=1&&value<=399;
 $('saveFilter').disabled=!filterLoaded||!filterReady||filterSaving||filterRecording||!valid||value===filterSavedHz;
}
function renderRecordIntervalControls(){
 const raw=$('recordInterval').value,value=Number(raw);
 const valid=/^[1-9]\d*$/.test(raw)&&Number.isInteger(value)&&value>=1&&value<=1000;
 $('saveRecordInterval').disabled=!filterLoaded||!filterReady||intervalSaving||filterRecording||!valid||value===intervalSavedSamples;
}
function renderRecordIntervalPeriod(){
 const raw=$('recordInterval').value;
 if(!sampleRateHz||!/^[1-9]\d*$/.test(raw)||Number(raw)>1000){$('recordIntervalPeriod').textContent='';return}
 const interval=Number(raw),period=(1000*interval/sampleRateHz).toLocaleString(t('locale'),{maximumFractionDigits:4});
 const rate=(sampleRateHz/interval).toLocaleString(t('locale'),{maximumFractionDigits:4});
 $('recordIntervalPeriod').textContent=t('record_interval_period',{period,rate});
}
async function loadFilterSettings(){
 try{
  const s=await api('/api/settings');
  filterSavedHz=Number(s.filter_hz);$('filterCutoff').value=String(filterSavedHz);
  intervalSavedSamples=Number(s.record_interval_samples);$('recordInterval').value=String(intervalSavedSamples);
  filterLoaded=true;renderFilterControls();renderRecordIntervalControls();renderRecordIntervalPeriod();
 }catch(e){filterLoaded=false;showError(e);renderFilterControls();renderRecordIntervalControls()}
}
$('filterCutoff').oninput=()=>{ $('filterStatus').textContent='';renderFilterControls() };
$('recordInterval').oninput=()=>{ $('recordIntervalStatus').textContent='';renderRecordIntervalControls();renderRecordIntervalPeriod() };
$('saveFilter').onclick=async()=>{
 const cutoff=Number($('filterCutoff').value);
 if(!/^(0|[1-9]\d*)$/.test($('filterCutoff').value)||!Number.isInteger(cutoff)||cutoff<1||cutoff>399||filterSaving||filterRecording)return;
 filterSaving=true;renderFilterControls();clearErrors();
 try{
  await command('filter','&filter_hz='+cutoff);
  filterSavedHz=cutoff;$('filterStatus').textContent=t('filter_saved');
 }catch(e){showError(e)}
 finally{filterSaving=false;renderFilterControls()}
};
$('saveRecordInterval').onclick=async()=>{
 const raw=$('recordInterval').value,interval=Number(raw);
 if(!/^[1-9]\d*$/.test(raw)||!Number.isInteger(interval)||interval<1||interval>1000||intervalSaving||filterRecording)return;
 intervalSaving=true;renderRecordIntervalControls();clearErrors();
 try{
  await command('record_interval','&interval_samples='+interval);
  intervalSavedSamples=interval;$('recordIntervalStatus').textContent=t('record_interval_saved');
 }catch(e){showError(e)}
 finally{intervalSaving=false;renderRecordIntervalControls()}
};
let wifiLoaded=false,wifiDirty=false,wifiBusy=false,wifiWaiting=false,wifiLastNetworks='',wifiScanning=false;
function renderWifiControls(){
 const client=$('wifiMode').value==='client';
 $('wifiClientFields').hidden=!client;
 $('wifiApply').textContent=t(client?'wifi_connect':'wifi_apply');
 $('wifiApply').disabled=!wifiLoaded||wifiBusy||wifiWaiting||wifiScanning;
 $('wifiScan').disabled=wifiBusy||wifiWaiting||wifiScanning;
 $('wifiMode').disabled=wifiBusy||wifiWaiting;
 $('wifiSsid').disabled=wifiBusy||wifiWaiting;
 $('wifiPassword').disabled=wifiBusy||wifiWaiting;
 $('wifiScan').textContent=t(wifiScanning?'wifi_scanning':'wifi_scan');
}
$('wifiMode').onchange=()=>{wifiDirty=true;renderWifiControls();if($('wifiMode').value==='client')scanWifi()};
$('wifiSsid').onchange=()=>{wifiDirty=true};
$('wifiPassword').oninput=()=>{wifiDirty=true};
async function scanWifi(){
 try{await api('/api/wifi/scan',true);wifiScanning=true;renderWifiControls()}
 catch(e){showWifiError(e)}
}
$('wifiScan').onclick=scanWifi;
$('wifiApply').onclick=async()=>{
 wifiBusy=true;renderWifiControls();$('wifiError').textContent='';
 const body='mode='+encodeURIComponent($('wifiMode').value)+'&ssid='+encodeURIComponent($('wifiSsid').value)+'&password='+encodeURIComponent($('wifiPassword').value);
 try{await api('/api/wifi',true,body);$('wifiPassword').value='';wifiDirty=false;wifiWaiting=true;$('wifiState').textContent=t('wifi_switching')}
 catch(e){showWifiError(e)}
 finally{wifiBusy=false;renderWifiControls()}
};
async function pollWifi(){
 try{
  const data=await api('/api/wifi'),s=data.wifi,n=data.networks;
  const wasWaiting=wifiWaiting;
  wifiWaiting=!!s.connecting;wifiScanning=!!n.scanning;
  if(!wifiLoaded||!wifiDirty||(wasWaiting&&!wifiWaiting&&s.error)){
   $('wifiMode').value=s.mode;
   if(wasWaiting&&!wifiWaiting)wifiDirty=false;
  }
  const selected=wifiLoaded?$('wifiSsid').value:s.ssid;
  const ssids=[...new Set([...(selected?[selected]:[]),...n.ssids.filter(Boolean)])];
  const signature=JSON.stringify(ssids);
  if(signature!==wifiLastNetworks){
   $('wifiSsid').replaceChildren();
   for(const ssid of ssids)$('wifiSsid').add(new Option(ssid,ssid));
   if(selected)$('wifiSsid').value=selected;
   wifiLastNetworks=signature;
  }
  wifiLoaded=true;renderWifiControls();
  $('wifiState').textContent=s.connecting?t('wifi_connecting'):(s.connected?t('wifi_connected',{ssid:s.ssid,ip:s.ip}):t('wifi_ap_active'));
  $('wifiError').textContent=s.error?t(L[s.error]?s.error:'request_error'):'';
 }catch(e){$('wifiState').textContent=t('wifi_unreachable');showWifiError(e)}
 finally{setTimeout(pollWifi,1000)}
}
if(isStatusPage){pollWifi();loadFilterSettings()}
function settingsQuery(){
 const limitMilli=Math.round(Number($('limit').value)*1000);
 return '&window_seconds='+encodeURIComponent($('window').value)+
  '&auto_y_axis='+($('auto').checked?1:0)+'&y_limit_milli='+limitMilli+
  '&chart_mode='+($('angleMode').checked?1:0)+'&axis_x='+($('axisX').checked?1:0)+
  '&axis_y='+($('axisY').checked?1:0)+'&axis_z='+($('axisZ').checked?1:0);
}
function saveSettings(){
 if(settingsSaving)return;
 settingsSaving=true;
 (async()=>{
  while(settingsSavePending){
   settingsSavePending=false;
   try{await command('settings',settingsQuery())}
   catch(e){settingsSavePending=false;showError(e)}
  }
  settingsSaving=false;
 })();
}
function queueSettingsSave(){
 if(!settingsLoaded||!Number.isFinite(Number($('limit').value))||Number($('limit').value)<0.01||Number($('limit').value)>100000)return;
 settingsSavePending=true;
 if(settingsTimer!==null)clearTimeout(settingsTimer);
 settingsTimer=setTimeout(()=>{settingsTimer=null;saveSettings()},300);
}
async function loadWebSettings(){
 try{
  const s=await api('/api/settings');
  $('window').value=String(s.window_seconds);
  $('auto').checked=!!s.auto_y_axis;
  $('limit').value=String(s.y_limit_milli/1000);
  $('angleMode').checked=Number(s.chart_mode)===1;$('accelerationMode').checked=!$('angleMode').checked;
  showAngles=$('angleMode').checked;renderYAxisControls();
  $('axisX').checked=!!s.axis_x;$('axisY').checked=!!s.axis_y;$('axisZ').checked=!!s.axis_z;
  settingsLoaded=true;draw();
 }catch(e){settingsLoaded=true;showError(e)}
}
function clearErrors(){$('error').textContent='';$('filesError').textContent=''}
function updateSensorControls(){
 $('pause').disabled=!sensorMask;
}
function action(id,fn){$(id).onclick=async()=>{try{clearErrors();await fn()}catch(e){showError(e)}}}
function confirmDelete(message){
 if(!$('deleteDialog').hidden)return Promise.resolve(false);
 const previous=document.activeElement;
 $('deleteQuestion').textContent=message;$('deleteDialog').hidden=false;
 return new Promise(resolve=>{
  const finish=accepted=>{$('deleteDialog').hidden=true;$('cancelDeletion').onclick=$('confirmDeletion').onclick=null;if(previous&&previous.focus)previous.focus();resolve(accepted)};
  $('cancelDeletion').onclick=()=>finish(false);$('confirmDeletion').onclick=()=>finish(true);
  $('deleteDialog').onkeydown=e=>{if(e.key==='Escape'){e.preventDefault();finish(false)}};
  $('cancelDeletion').focus();
 });
}
function updateSelection(){
 const locked=fileBusy||fileLoading;
 let available=0;for(const [name,box] of fileChecks){if(!box.dataset.active)++available;box.checked=selected.has(name);box.disabled=locked||!!box.dataset.active}
 $('selectionCount').textContent=t('selected_files',{count:selected.size});
 $('selectAll').disabled=locked||!available;$('selectAll').checked=available>0&&selected.size===available;$('selectAll').indeterminate=selected.size>0&&selected.size<available;
 $('downloadSelected').disabled=$('deleteSelected').disabled=locked||!selected.size;
 $('refresh').disabled=locked;$('previous').disabled=locked||offset===0;$('next').disabled=locked||!nextOffset;
}
$('selectAll').onchange=()=>{if(fileBusy||fileLoading)return;selected.clear();if($('selectAll').checked)for(const [name,box] of fileChecks)if(!box.dataset.active)selected.add(name);updateSelection()};
action('deleteSelected',async()=>{
 if(fileBusy||fileLoading||!selected.size)return;
 const names=[...selected];
 if(!await confirmDelete(t('confirm_delete_selected',{count:names.length,names:names.join('\n')})))return;
 fileBusy=true;updateSelection();$('fileStatus').textContent=t('deleting_files');
 let deleted=0,failed=0,lastError=null;
 try{
  for(const name of names){try{await command('delete','&name='+encodeURIComponent(name)+(fileFolder==='logs'?'&folder=logs':''));++deleted}catch(e){++failed;lastError=e}}
  try{await loadFiles(offset)}catch(e){lastError=e}
  $('fileStatus').textContent=t('delete_summary',{deleted,failed});if(lastError)showError(lastError);
 }finally{fileBusy=false;updateSelection()}
});
action('downloadSelected',()=>{
 if(fileBusy||fileLoading||!selected.size)return;
 $('downloadNames').value=[...selected].join(',');
 $('downloadSelectionForm').action='/api/download'+(fileFolder==='logs'?'?folder=logs':'');
 $('fileStatus').textContent=t('download_archive');$('downloadSelectionForm').submit();
});
$('downloadFrame').onload=()=>{
 try{const text=$('downloadFrame').contentDocument.body.textContent;if(!text)return;const data=JSON.parse(text);if(data.error){const e=Error(L[data.error]?t(data.error):t('archive_error'));e.localized=true;showError(e)}}catch(e){showError(e)}
};
action('start',()=>command('start'));action('stop',()=>command('stop'));action('mount',()=>command('mount'));
action('detectAccelerometers',()=>command('detect_accelerometers'));
action('time',()=>command('time','&ms='+Date.now()));
$('manage').onclick=()=>{window.location.href='/files'};
$('statusLink').onclick=()=>{window.location.href='/status'};
$('filesBack').onclick=()=>{window.location.href='/'};
action('refresh',()=>{if(!fileBusy&&!fileLoading)return loadFiles(offset)});action('previous',()=>{if(!fileBusy&&!fileLoading)return loadFiles(Math.max(0,offset-32))});action('next',()=>{if(!fileBusy&&!fileLoading)return loadFiles(nextOffset)});
$('fileFolder').onchange=()=>{if(fileBusy||fileLoading)return;fileFolder=$('fileFolder').value;loadFiles(0).catch(showError)};
$('pause').onclick=()=>{paused=!paused;$('pause').textContent=t(paused?'resume':'pause');if(!paused)draw()};
function renderYAxisControls(){
 $('auto').disabled=showAngles;
 $('limit').disabled=showAngles||$('auto').checked;
}
$('auto').onchange=()=>{renderYAxisControls();draw();queueSettingsSave()};
$('accelerationMode').onchange=()=>{showAngles=false;renderYAxisControls();draw();queueSettingsSave()};
$('angleMode').onchange=()=>{showAngles=true;renderYAxisControls();draw();queueSettingsSave()};
$('limit').onchange=()=>{draw();queueSettingsSave()};
$('window').onchange=()=>{draw();queueSettingsSave()};
$('axisX').onchange=()=>{draw();queueSettingsSave()};
$('axisY').onchange=()=>{draw();queueSettingsSave()};
$('axisZ').onchange=()=>{draw();queueSettingsSave()};
function valueForPlot(point,axis){
 return point[axis+(showAngles?7:3)];
}
// Keep real points (including extrema) in time order; never bridge actual gaps.
function reducePlot(data,axis,start,end,pixels){
 const result=[];let bucket=-1,first=-1,min=-1,max=-1,last=-1,previous=null,previousFlags=0,breakBefore=true;
 function flush(){
  if(first<0)return;
  const indices=[first,min,max,last].sort((a,b)=>a-b);let seen=-1;
  for(const index of indices)if(index!==seen){result.push({point:data[index],move:index===first&&breakBefore});seen=index}
  first=-1;
 }
 for(let index=0;index<data.length;index++){
  const point=data[index];if(point[2]<start||point[2]>end)continue;
  const gap=previous===null||point[2]-previous>20000||point[10]||((point[6]&2)&&!(previousFlags&2));
  const next=Math.floor((point[2]-start)*Math.max(1,pixels)/Math.max(1,end-start));
  if(gap||next!==bucket){flush();bucket=next;breakBefore=!!gap}
  if(first<0)first=min=max=last=index;
  else{if(valueForPlot(point,axis)<valueForPlot(data[min],axis))min=index;if(valueForPlot(point,axis)>valueForPlot(data[max],axis))max=index;last=index}
  previous=point[2];previousFlags=point[6];
 }
 flush();return result;
}
function decodeLive(buffer){
 const bad=()=>{const error=Error(t('live_invalid'));error.localized=true;throw error};
 if(buffer.byteLength<24)bad();const view=new DataView(buffer);
 if(view.getUint32(0,true)!==0x4c574341||view.getUint16(4,true)!==1||view.getUint16(6,true)!==40)bad();
 const count=view.getUint16(16,true),rate=view.getUint16(18,true),flags=view.getUint32(20,true);
 if(count>1024||buffer.byteLength!==24+count*40||rate<1||rate>1000||(flags&~3))bad();
 const result={boot_id:view.getUint32(8,true),next:view.getUint32(12,true),gap:!!(flags&1),more:!!(flags&2),samples:[]};
 for(let i=0,at=24;i<count;i++,at+=40){
  const sensor=view.getUint8(at+4),sampleFlags=view.getUint8(at+5),us=view.getUint32(at+8,true)+view.getUint32(at+12,true)*4294967296;
  if(sensor>3||(sampleFlags&~7)||view.getUint16(at+6,true)||!Number.isSafeInteger(us))bad();
  const point=[view.getUint32(at,true),sensor,us,view.getFloat32(at+16,true),view.getFloat32(at+20,true),view.getFloat32(at+24,true),sampleFlags,view.getFloat32(at+28,true),view.getFloat32(at+32,true),view.getFloat32(at+36,true)];
  if([3,4,5,7,8,9].some(index=>!Number.isFinite(point[index])))bad();result.samples.push(point);
 }
 return result;
}
async function fetchLive(){
 const response=await fetch('/api/live?after='+after+'&format=bin',{cache:'no-store'});
 if(!response.ok){const data=await response.json(),error=Error(L[data.error]?t(data.error):t('request_error'));error.localized=true;throw error}
 return decodeLive(await response.arrayBuffer());
}
function draw(){
 if(paused||!isMeasurementPage)return;
 const span=Number($('window').value)*1e6,end=latest,start=end-span;
 charts.forEach((canvas,s)=>{
  const ratio=window.devicePixelRatio||1,w=canvas.clientWidth,h=230;canvas.width=Math.round(w*ratio);canvas.height=Math.round(h*ratio);
  const c=canvas.getContext('2d');c.scale(ratio,ratio);const left=56,right=w-12,top=16,bottom=h-28;
  let bound=Number($('limit').value);if(!Number.isFinite(bound)||bound<=0)bound=20;
  const data=histories[s];const selectedAxes=[$('axisX').checked, $('axisY').checked, $('axisZ').checked];if(showAngles||$('auto').checked){bound=1;for(const p of data)if(p[2]>=start)for(let a=0;a<3;a++)if(selectedAxes[a])bound=Math.max(bound,Math.abs(valueForPlot(p,a)));bound*=1.1}
  c.font='12px system-ui';c.fillStyle='#b4c6d9';c.strokeStyle='#405267';
  for(let i=0;i<5;i++){const y=top+(bottom-top)*i/4;c.beginPath();c.moveTo(left,y);c.lineTo(right,y);c.stroke();c.fillText((bound*(1-i/2)).toFixed(1),0,y+4)}
  c.textAlign='right';c.fillText(t(showAngles?'angle_unit':'unit'),right,10);c.textAlign='left';c.fillText(t('seconds_ago',{seconds:$('window').value}),left,h-8);c.textAlign='right';c.fillText(t('now'),right,h-8);c.textAlign='left';
  for(let a=0;a<3;a++){if(!selectedAxes[a])continue;
   c.beginPath();c.strokeStyle=colors[a];
   for(const item of reducePlot(data,a,start,end,Math.ceil(right-left))){const p=item.point,x=left+(p[2]-start)/span*(right-left),y=top+(bound-valueForPlot(p,a))/(2*bound)*(bottom-top);
    if(item.move)c.moveTo(x,Math.max(top,Math.min(bottom,y)));else c.lineTo(x,Math.max(top,Math.min(bottom,y)));}
   c.stroke();
  }
 });
}
if(isMeasurementPage)new ResizeObserver(draw).observe($('charts'));
async function pollLive(){
 let received=false,more=false;
 try{
  const data=await fetchLive();more=data.more;
  if(liveBoot!==null&&data.boot_id!==liveBoot){histories.forEach(h=>h.length=0);latest=0;liveGaps=0;liveBreakMask=0;clockAt=null;attemptedSync=false}
  liveBoot=data.boot_id;after=data.next;if(data.gap){++liveGaps;liveBreakMask=15}
  updateSensorControls();
  for(const p of data.samples){const bit=1<<p[1];if(liveBreakMask&bit){p[10]=true;liveBreakMask&=~bit}histories[p[1]].push(p);latest=Math.max(latest,p[2])}
  for(const data of histories){let n=0;while(n<data.length&&data[n][2]<latest-60e6)++n;if(n)data.splice(0,n);if(data.length>49000)data.splice(0,data.length-49000)}draw();
  received=true;
 }catch(e){showError(e)}finally{setTimeout(pollLive,more?0:100)}
 return received;
}
async function initializeMeasurement(){
 await loadWebSettings();
 await pollLive();
}
function renderUsageValue(name,value){
 const valid=typeof value==='number'&&Number.isFinite(value)&&value>=0&&value<=100;
 const text=valid?t('usage_percent',{value:value.toLocaleString(t('locale'),{minimumFractionDigits:1,maximumFractionDigits:1})}):t('usage_unavailable');
 const bar=$(name+'Bar');$(name+'Value').textContent=text;bar.max=100;bar.value=valid?value:0;
 bar.setAttribute('aria-valuetext',text);bar.setAttribute('data-available',valid?'true':'false');
}
function renderSystemUsage(sample){
 if(!isStatusPage)return;
 const fresh=sample&&typeof sample.sample_age_ms==='number'&&Number.isFinite(sample.sample_age_ms)&&sample.sample_age_ms>=0&&sample.sample_age_ms<=2500;
 usageExpires=fresh?performance.now()+2500-sample.sample_age_ms:null;
 const cpu=fresh&&Array.isArray(sample.cpu_load_pct)?sample.cpu_load_pct:[];
 renderUsageValue('cpu0',cpu[0]);renderUsageValue('cpu1',cpu[1]);
 renderUsageValue('ram',fresh?sample.ram_used_pct:null);renderUsageValue('psram',fresh?sample.psram_used_pct:null);
}
async function pollStatus(){
 const started=performance.now();
 try{
  const s=await api('/api/status');
  renderSystemUsage(s.system);
  $('manage').disabled=!!s.mounting||(s.sd!=='sd_ready'&&s.sd!=='sd_full');
  if(Number.isInteger(s.sd_attempts)&&typeof s.sd_step==='string'){
   const clock=(Number(s.sd_spi_hz)/1000000).toLocaleString(t('locale'),{maximumFractionDigits:2});
   const stages={spi:'sd_stage_spi',mount:'sd_stage_mount',card:'sd_stage_card',filesystem:'sd_stage_filesystem',probe:'sd_stage_probe',directory:'sd_stage_directory',ready:'sd_stage_ready'};
   const stage=stages[s.sd_step]?t(stages[s.sd_step]):t('sd_not_checked');
   $('sdDiagnostics').textContent=t('sd_diagnostics',{attempts:s.sd_attempts,clock,stage,result:s.sd_fatfs_result>=0?s.sd_fatfs_result:t('sd_not_checked')});
  }else $('sdDiagnostics').textContent='';
  if(isStatusPage){
   filterRecording=!!s.recording;filterReady=!s.mounting&&s.sd==='sd_ready';
   if(Number.isFinite(Number(s.sample_rate_hz))&&Number(s.sample_rate_hz)>0){
    sampleRateHz=Number(s.sample_rate_hz);
    const period=(1000/sampleRateHz).toLocaleString(t('locale'),{maximumFractionDigits:4});
    $('samplePeriod').textContent=t('sample_period',{rate:sampleRateHz,period});
    renderRecordIntervalPeriod();
   }
   renderFilterControls();renderRecordIntervalControls();
  }
  const detecting=!!s.sensor_detection;
  $('detectAccelerometers').textContent=t(detecting?'detecting_accelerometers':'detect_accelerometers');
  $('detectAccelerometers').disabled=!!s.mounting||!!s.recording||detecting;
  $('mount').disabled=!!s.mounting||!!s.recording||detecting;
  if(Number.isInteger(s.sensors))$('sensorStatus').textContent=Array.from({length:4},(_,index)=>{
   const port=t('port_title',{number:index+1}),status=t((s.sensors&(1<<index))?'adxl_detected':'adxl_not_detected');
   return t('adxl_port_status',{port,status});
  }).join(' | ');
  if(s.mounting){$('sd').textContent=t('sd_mounting');$('start').disabled=true;return}
  clockMs=s.unix_ms;clockAt=performance.now();clockSynced=s.synced;
  renderClock();
  $('sd').textContent=t('storage',{status:t(s.sd),used:bytes(s.used),free:bytes(Math.max(0,s.total-s.used)),total:bytes(s.total)});
  $('loss').textContent=t('loss',{lost:s.lost,fifo:s.fifo,live:liveGaps});
  $('start').disabled=s.recording||s.sd!=='sd_ready'||!s.sensors;$('stop').disabled=!s.recording;
  sensorMask=s.sensors;updateSensorControls();
  if(!s.synced&&!attemptedSync){attemptedSync=true;await command('time','&if_unsynced=1&ms='+Date.now())}
 }catch(e){$('manage').disabled=true;renderSystemUsage(null);clockAt=null;renderClock();showError(e)}finally{setTimeout(pollStatus,Math.max(0,1000-(performance.now()-started)))}
}
function renderClock(){
 if(usageExpires!==null&&performance.now()>usageExpires)renderSystemUsage(null);
 // The browser timer only expires old snapshots; it never advances ESP time.
 const stale=clockAt===null||performance.now()-clockAt>clockMaxAgeMs;
 const text=stale?t('clock_unavailable'):clockSynced?t('clock',{time:new Date(clockMs).toLocaleString(t('locale'))}):t('unsynced');
 $('clock').textContent=text;$('measurementClock').textContent=text;
}
renderSystemUsage(null);renderClock();
setInterval(renderClock,250);
function recordingDate(file){
 if(file.name.startsWith('unsynced_'))return t('unsynced');
 const archive=file.name.match(/^(\d{4})-(\d{2})-(\d{2})\.tar$/);
 if(archive)return new Date(Date.UTC(Number(archive[1]),Number(archive[2])-1,Number(archive[3]))).toLocaleDateString(t('locale'),{timeZone:'UTC'});
 const parts=file.name.match(/^(\d{4})-(\d{2})-(\d{2})_(\d{2})-(\d{2})-(\d{2})(?=_|\.csv$)/);
 const ms=parts?Date.UTC(Number(parts[1]),Number(parts[2])-1,Number(parts[3]),Number(parts[4]),Number(parts[5]),Number(parts[6])):file.unix_s*1000;
 return new Date(ms).toLocaleString(t('locale'));
}
async function loadFiles(page){
 fileLoading=true;updateSelection();
 $('fileStatus').textContent=t('files_loading');
 try{
 const data=await api('/api/files?offset='+page+(fileFolder==='logs'?'&folder=logs':''));offset=page;nextOffset=data.next;$('fileRows').replaceChildren();selected.clear();fileChecks.clear();
 $('fileStatus').textContent=data.files.length?'':t('files_empty');
 for(const f of data.files){
  const row=document.createElement('tr'),selection=document.createElement('td'),box=document.createElement('input');box.type='checkbox';box.setAttribute('aria-label',t('select_file',{name:f.name}));box.dataset.active=f.active?'1':'';box.disabled=!!f.active;
  box.onchange=()=>{if(fileBusy||fileLoading||f.active)return;if(box.checked)selected.add(f.name);else selected.delete(f.name);updateSelection()};fileChecks.set(f.name,box);selection.append(box);row.append(selection);
  for(const text of [f.name,recordingDate(f),bytes(f.size)]){const cell=document.createElement('td');cell.textContent=text;row.append(cell)}
  const cell=document.createElement('td'),link=document.createElement('a');link.textContent=t('download');link.href='/api/download?name='+encodeURIComponent(f.name)+(fileFolder==='logs'?'&folder=logs':'');link.download=f.name;
  if(!f.active)cell.append(link);else cell.textContent=t('active_file');
  const button=document.createElement('button');button.textContent=t('delete');button.disabled=f.active;button.onclick=async()=>{
   if(fileBusy||fileLoading||f.active||!await confirmDelete(t('confirm_delete',{name:f.name})))return;
   fileBusy=true;updateSelection();button.disabled=true;
   try{await command('delete','&name='+encodeURIComponent(f.name)+(fileFolder==='logs'?'&folder=logs':''));await loadFiles(page)}catch(e){showError(e)}finally{fileBusy=false;button.disabled=f.active;updateSelection()}
  };cell.append(' ',button);row.append(cell);$('fileRows').append(row);
 }
 updateSelection();
 }catch(e){$('fileStatus').textContent=e.localized?e.message:t('external_error',{error:e.message||String(e)});throw e}
 finally{fileLoading=false;updateSelection()}
}
if(isFilesPage)loadFiles(0).catch(showError);
else{if(isMeasurementPage)initializeMeasurement();pollStatus()}
</script></body></html>
)WEBRESOURCE";
