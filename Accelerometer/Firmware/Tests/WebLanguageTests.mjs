// Optional Node.js regression test. The normal firmware/C# build needs no Node.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import {execFileSync} from 'node:child_process';
import {randomUUID} from 'node:crypto';

export async function testWebLanguage(root) {
  const fixture = path.join(root, 'Accelerometer/Tests/work', 'web-language-' + randomUUID());
  const firmware = path.join(fixture, 'Accelerometer/Firmware');
  fs.mkdirSync(path.join(firmware, 'Accelerometer'), {recursive:true});
  fs.mkdirSync(path.join(fixture, 'INI'));
  for (const file of ['Prepare-Firmware.ps1','WebUi.html'])
    fs.copyFileSync(path.join(root, 'Accelerometer/Firmware', file), path.join(firmware, file));
  const catalogFile = path.join(fixture, 'INI/Language.ini');
  const original = fs.readFileSync(path.join(root, 'INI/Language.ini'), 'utf8');
  const start = original.indexOf('[AccelerometerWeb]');
  const replacement = {
    title:'Localized title with deliberately longer wording', start:'Localized start with deliberately longer wording',
    resume:'Localized resume', storage:'Storage {status} / {free} / {used} / {total}',
    state:'State {state} {path} {sensors}', loss:'Loss {lost} {fifo} {live}',
    clock:'Clock {time}', clock_unavailable:'Localized ESP time unavailable without a current device response', unsynced:'No synchronized clock', sd_ready:'Storage ready',
    recording:'Recording active', port_title:'Localized sensor port {number} with longer wording',
    sd_mounting:'Localized card detection in progress',
    checking_status:'Localized checking status', start_blocked:'Blocked: {reason}',
    sensors_missing:'Localized at least one sensor required', files_loading:'Localized loading recordings',
    files_empty:'Localized no recordings', sd_missing:'Localized no card', sd_error:'Localized card read failure',
    back:'Localized back to the measurement page with longer wording',files:'Localized file management',
    detect_accelerometers:'Localized re-detect all accelerometers with longer wording',
    detecting_accelerometers:'Localized detecting all accelerometers',
    select_page:'Localized select current page',select_file:'Localized select file {name}',
    selected_files:'Localized selected count {count}',download_selected:'Localized download selection',
    delete_selected:'Localized delete selection',cancel_delete:'Localized cancel deletion',
    confirm_delete:'Confirm deletion of {name}?',
    confirm_delete_selected:'Localized delete {count} files: {names}',
    deleting_files:'Localized deleting',delete_summary:'Localized deleted {deleted}, failed {failed}',
    download_archive:'Localized preparing archive',archive_error:'Localized archive failure',
    file_folder:'Localized folder',recordings_folder:'Localized measurements',logs_folder:'Localized runtime logs',
    axis_x:'Localized X', unit:'Localized acceleration unit', angle_unit:'Localized degree unit', now:'Localized current time label',
    chart_type:'Localized chart values',acceleration:'Localized acceleration',angles:'Localized angles',
    limit_acceleration:'Localized acceleration limit',limit_angle:'Localized angle limit',
    external_error:'External detail: {error}',
    invalid_file:'Localized missing file failure',request_error:'Localized unknown request failure',
    file_date:'Localized recording start date',
    status_link:'Localized navigation to detailed device status and information',
    measurements_link:'Localized navigation back to the live measurement interface',
    filter_cutoff:'Localized accelerometer filter cutoff frequency (Hz)',
    filter_save:'Localized save filter settings',
    filter_hint:'Localized filter hint: zero disables it; cutoff at or above Nyquist bypasses filtering',
    filter_saved:'Localized filter setting saved',
    record_interval:'Localized stored sample interval',
    record_interval_save:'Localized save storage interval',
    record_interval_saved:'Localized storage interval saved',
    record_interval_hint:'Localized storage interval hint; live and USB samples remain unchanged',
    sample_period:'Localized period {period} ms at {rate} Hz',
    record_interval_period:'Localized effective SD recording sample period {period} milliseconds, corresponding to a storage rate of {rate} samples per second',
    wifi_mode:'Localized wireless network operating mode with longer wording',
    wifi_ap:'Localized Access Point mode',wifi_client:'Localized Client mode',
    wifi_ssid:'Localized available wireless network name',wifi_password:'Localized wireless password',
    wifi_scan:'Localized scan available wireless networks with longer wording',
    wifi_scanning:'Localized scanning wireless networks',wifi_connect:'Localized connect to the selected wireless network',
    wifi_apply:'Localized activate Access Point mode',wifi_switching:'Localized applying wireless settings',
    wifi_connecting:'Localized connecting to the selected wireless network',
    wifi_connected:'Localized connected to {ssid}; address {ip}',
    wifi_ap_active:'Localized Access Point active',wifi_unreachable:'Localized wireless connection unavailable',
    wifi_connect_error:'Localized wireless connection failed and Access Point restored',
    wifi_save_error:'Localized wireless settings save failed',wifi_settings_error:'Localized wireless settings load failed',
    wifi_scan_error:'Localized wireless network scan failed',wifi_ap_error:'Localized Access Point startup failed'
  };
  let section = original.slice(start);
  for (const [key,value] of Object.entries(replacement))
    section = section.replace(new RegExp('^'+key+'\\s*=.*$', 'm'), key+' = '+value);
  const translated = original.slice(0,start)+section;
  fs.writeFileSync(catalogFile, translated, 'utf8');
  const generate = () => execFileSync('powershell.exe',['-NoProfile','-ExecutionPolicy','Bypass','-File',path.join(firmware,'Prepare-Firmware.ps1')],{encoding:'utf8',stdio:'pipe'});
  generate();
  const header = fs.readFileSync(path.join(firmware,'Accelerometer/WebAssets.generated.h'),'utf8');
  const html = header.split('R"WEBRESOURCE(')[1].split(')WEBRESOURCE"')[0];
  const script = html.match(/<script>([\s\S]*?)<\/script>/)[1];
  const drawLabels=[],intervals=[],commands=[],requests=[],settingsTimers=[]; let performanceNow=1000;
  class Element {
    constructor(tag='div'){this.tag=tag;this.children=[];this.textContent='';this.value='';this.checked=true;this.clientWidth=640;this.hidden=true;this.dataset={}}
    append(...children){this.children.push(...children)}
    replaceChildren(...children){this.children=children}
    setAttribute(name,value){this[name]=value}
    submit(){this.submitted=true}
    focus(){this.focused=true}
    add(option){this.children.push(option);if(this.children.length===1)this.value=option.value}
    getContext(){return {scale(){},beginPath(){},moveTo(){},lineTo(){},stroke(){},fillText(value){drawLabels.push(value)}}}
  }
  const ids=new Map([...html.matchAll(/\bid="([^"]+)"/g)].map(m=>[m[1],new Element()]));
  const staticLabels=[...html.matchAll(/data-i18n="([^"]+)"/g)].map(m=>{const e=new Element();e.dataset.i18n=m[1];return e});
  let status={sd:'sd_ready',state:'recording',recording:true,path:'/recordings/test.csv',total:1000000,used:1000,lost:3,fifo:4,sensors:15,sensor_detection:false,synced:false,unix_ms:1700000000000};
  let live={boot_id:1,next:0,gap:false,samples:[]};
  const sandbox={document:{title:'',documentElement:{},getElementById:id=>ids.get(id),querySelectorAll:()=>staticLabels,createElement:tag=>new Element(tag)},
    window:{devicePixelRatio:1,location:{pathname:'/'}},Option:function(text,value){this.text=text;this.value=value},ResizeObserver:class{observe(){}},
    performance:{now:()=>performanceNow},setTimeout:(fn,delay)=>{if(delay===300){settingsTimers.push(fn);return settingsTimers.length}},clearTimeout(){},setInterval:fn=>intervals.push(fn),
    confirm:()=>{throw Error('Native confirm is unavailable in this captive window')},fetch:async(url)=>{
      requests.push(url);
      let data={};
      if(url.startsWith('/api/status'))data=status;
      if(url.startsWith('/api/live'))data=live;
      if(url.startsWith('/api/settings'))data={window_seconds:10,auto_y_axis:true,y_limit_milli:20000,chart_mode:0,axis_x:true,axis_y:true,axis_z:true};
      if(url.startsWith('/api/files'))data=url.includes('folder=logs')
        ?{next:0,files:[
          {name:'boot_ab123456_1234.log',size:20,unix_s:0,active:true},
          {name:'boot_cd789012_5678.log',size:30,unix_s:0,active:false}
        ]}
        :{next:0,files:[
          {name:'unsynced_test.csv',size:10,unix_s:0,active:false},
          {name:'2026-12-14_19-30-00_s1_0.csv',size:10,unix_s:0,active:false},
          {name:'legacy.csv',size:10,unix_s:1700000000,active:true}
        ]};
      if(url.startsWith('/api/command'))commands.push(url);
      return {ok:true,json:async()=>data};
    }};
  const context=vm.createContext(sandbox);vm.runInContext(script,context);
  for(let i=0;i<5;i++)await new Promise(resolve=>setImmediate(resolve));
  assert.equal(vm.runInContext('valueForPlot([0,0,100,9.81,0,0,0,0,0,0],0)',context),9.81);
  assert(requests.includes('/api/settings'));
  assert(!requests.some(url=>url.startsWith('/api/wifi')));
  assert.equal(ids.get('window').value,'10');
  assert.equal(ids.get('auto').checked,true);
  assert.equal(ids.get('limit').value,'20');
  assert.equal(ids.get('limit').disabled,true);
  ids.get('window').value='30';ids.get('auto').checked=false;ids.get('limit').value='35';
  ids.get('angleMode').checked=true;ids.get('axisX').checked=false;ids.get('axisY').checked=true;ids.get('axisZ').checked=false;
  ids.get('angleMode').onchange();settingsTimers.at(-1)();
  for(let i=0;i<5;i++)await Promise.resolve();
  assert(commands.includes('/api/command?do=settings&window_seconds=30&auto_y_axis=0&y_limit_milli=35000&chart_mode=1&axis_x=0&axis_y=1&axis_z=0'));
  ids.get('window').value='10';ids.get('auto').checked=true;ids.get('limit').value='20';
  ids.get('accelerationMode').checked=true;ids.get('axisX').checked=true;ids.get('axisY').checked=true;ids.get('axisZ').checked=true;
  ids.get('accelerationMode').onchange();
  assert.equal(sandbox.document.title,replacement.title);
  assert.equal(ids.get('statusPage').hidden,true);
  assert.equal(ids.get('measurementPage').hidden,false);
  assert.equal(ids.get('filesPage').hidden,true);
  assert.equal(staticLabels.find(e=>e.dataset.i18n==='start').textContent,replacement.start);
  assert.equal(staticLabels.find(e=>e.dataset.i18n==='file_folder').textContent,replacement.file_folder);
  assert.equal(staticLabels.find(e=>e.dataset.i18n==='recordings_folder').textContent,replacement.recordings_folder);
  assert.equal(staticLabels.find(e=>e.dataset.i18n==='logs_folder').textContent,replacement.logs_folder);
  assert.equal(staticLabels.find(e=>e.dataset.i18n==='file_date').textContent,replacement.file_date);
  assert.equal(staticLabels.find(e=>e.dataset.i18n==='status_link').textContent,replacement.status_link);
  assert.equal(staticLabels.find(e=>e.dataset.i18n==='measurements_link').textContent,replacement.measurements_link);
  assert.equal(staticLabels.find(e=>e.dataset.i18n==='chart_type').textContent,replacement.chart_type);
  assert.equal(staticLabels.find(e=>e.dataset.i18n==='acceleration').textContent,replacement.acceleration);
  assert.equal(staticLabels.find(e=>e.dataset.i18n==='angles').textContent,replacement.angles);
  assert.match(html, /id="statusLink" href="\/status"/);
  assert.match(html, /id="measurementsLink" href="\/"/);
  assert.match(html, /<main id="filesPage" hidden>[\s\S]*?id="filesBack"[\s\S]*?id="fileRows"[\s\S]*?<\/main>/);
  assert.equal(staticLabels.find(e=>e.dataset.i18n==='back').textContent,replacement.back);
  assert.equal(staticLabels.find(e=>e.dataset.i18n==='detect_accelerometers').textContent,replacement.detect_accelerometers);
  assert.equal(sandbox.document.documentElement.lang,'en');
  assert.match(html, /<main id="statusPage"[\s\S]*?id="detectAccelerometers"[\s\S]*?id="mount"[\s\S]*?<\/main>/);
  assert(!html.match(/<main id="measurementPage"[\s\S]*?<\/main>/)[0].includes('id="detectAccelerometers"'));
  assert(!html.match(/<main id="measurementPage"[\s\S]*?<\/main>/)[0].includes('id="mount"'));
  assert.match(html, /<main id="statusPage"[\s\S]*?id="time"[\s\S]*?<\/main>/);
  const measurements=html.match(/<main id="measurementPage"[\s\S]*?<\/main>/)[0];
  assert(!measurements.includes('id="time"'));
  assert(measurements.indexOf('id="measurementClock"')<measurements.indexOf('class="toolbar"'));
  assert.match(measurements,/id="axisX"[^>]*type="checkbox"[^>]*checked/);
  assert.match(measurements,/id="axisY"[^>]*type="checkbox"[^>]*checked/);
  assert.match(measurements,/id="axisZ"[^>]*type="checkbox"[^>]*checked/);
  assert.match(measurements,/id="accelerationMode"[^>]*name="chartMode"[^>]*type="radio"/);
  assert.match(measurements,/id="angleMode"[^>]*name="chartMode"[^>]*type="radio"/);
  assert(!measurements.includes('zero'));
  assert.match(measurements,/id="pause"[^>]*disabled/);
  assert(!measurements.includes('id="zeroing"'));
  assert.match(html, /<form id="downloadSelectionForm" action="\/api\/download" method="post" enctype="text\/plain" target="downloadFrame">/);
  for(let i=0;i<4;i++)assert.equal(ids.get('charts').children[i].children[0].textContent,replacement.port_title.replace('{number}',String(i+1)));
  assert.equal(ids.get('state').textContent,'State Recording active /recordings/test.csv 1111');
  assert.match(ids.get('sd').textContent,/^Storage Storage ready/);
  const readyStatus=status;
  const detectButton=ids.get('detectAccelerometers');
  status={...readyStatus,recording:false,sensor_detection:false};await vm.runInContext('pollStatus()',context);
  assert.equal(detectButton.disabled,false);
  assert.equal(detectButton.textContent,replacement.detect_accelerometers);
  await detectButton.onclick();
  assert(commands.includes('/api/command?do=detect_accelerometers'));
  status={...status,sensor_detection:true};await vm.runInContext('pollStatus()',context);
  assert.equal(detectButton.disabled,true);
  assert.equal(detectButton.textContent,replacement.detecting_accelerometers);
  status={...status,sensor_detection:false};await vm.runInContext('pollStatus()',context);
  assert.equal(detectButton.disabled,false);
  assert.equal(detectButton.textContent,replacement.detect_accelerometers);
  assert.equal(ids.get('loss').textContent,'Loss 3 4 0');
  assert.equal(ids.get('start').disabled,false);
  live={...live,next:1,samples:[[0,0,10000000,11*0.038245935,0,0,0,12.5,-45,90]]};
  await vm.runInContext('pollLive()',context);
  ids.get('angleMode').checked=true;ids.get('angleMode').onchange();
  assert.equal(vm.runInContext('valueForPlot(histories[0][0],0)',context),12.5);
  assert.equal(vm.runInContext('valueForPlot(histories[0][0],1)',context),-45);
  assert.equal(vm.runInContext('valueForPlot(histories[0][0],2)',context),90);
  assert.equal(ids.get('limitLabel').textContent,replacement.limit_angle);
  assert(drawLabels.includes(replacement.angle_unit));
  ids.get('accelerationMode').checked=true;ids.get('accelerationMode').onchange();
  assert(Math.abs(vm.runInContext('valueForPlot(histories[0][0],0)',context)-11*0.038245935)<1e-12);
  assert.equal(ids.get('limitLabel').textContent,replacement.limit_acceleration);
  assert.equal(ids.get('error').textContent,'');
  assert.equal(ids.get('start').disabled,false);
  status={mounting:true};await vm.runInContext('pollStatus()',context);
  assert.equal(ids.get('sd').textContent,replacement.sd_mounting);
  assert.equal(ids.get('mount').disabled,true);
  assert.equal(ids.get('start').disabled,true);
  assert.equal(ids.get('error').textContent,'');
  status={...readyStatus,recording:false};await vm.runInContext('pollStatus()',context);
  assert.equal(ids.get('mount').disabled,false);
  assert.equal(ids.get('start').disabled,false);
  assert.match(ids.get('sd').textContent,/^Storage Storage ready/);
  for(let sensors=0;sensors<16;sensors++){
    status={...readyStatus,recording:false,sensors};await vm.runInContext('pollStatus()',context);
    assert.equal(ids.get('start').disabled,sensors===0);
    assert.equal(ids.get('pause').disabled,sensors===0);
    await vm.runInContext('pollLive()',context);
    assert.equal(ids.get('pause').disabled,sensors===0);
  }
  assert.equal(ids.get('pause').disabled,false);
  ids.get('pause').onclick();
  status={...readyStatus,sensors:0};await vm.runInContext('pollStatus()',context);
  assert.equal(ids.get('pause').disabled,true);
  assert.equal(ids.get('pause').textContent,replacement.resume);
  status={...readyStatus,sensors:4};await vm.runInContext('pollStatus()',context);
  assert.equal(ids.get('pause').disabled,false);
  assert.equal(ids.get('pause').textContent,replacement.resume);
  ids.get('pause').onclick();
  status={...readyStatus,recording:false,sd:'sd_missing'};await vm.runInContext('pollStatus()',context);
  assert.equal(ids.get('start').disabled,true);
  status=readyStatus;
  intervals[0]();assert.equal(ids.get('clock').textContent,replacement.unsynced);
  assert.equal(ids.get('measurementClock').textContent,replacement.unsynced);
  status={...status,synced:true};await vm.runInContext('pollStatus()',context);intervals[0]();
  assert.match(ids.get('clock').textContent,/^Clock /);
  assert.equal(ids.get('measurementClock').textContent,ids.get('clock').textContent);
  performanceNow+=2000;intervals[0]();
  const reportedClock='Clock '+new Date(status.unix_ms).toLocaleString('en');
  assert.equal(ids.get('measurementClock').textContent,reportedClock);
  performanceNow+=1001;intervals[0]();
  assert.equal(ids.get('measurementClock').textContent,replacement.clock_unavailable);
  assert.equal(ids.get('clock').textContent,replacement.clock_unavailable);
  status={...status,unix_ms:status.unix_ms+9000};await vm.runInContext('pollStatus()',context);
  assert.equal(ids.get('measurementClock').textContent,'Clock '+new Date(status.unix_ms).toLocaleString('en'));
  const clockFetch=sandbox.fetch;
  sandbox.fetch=async()=>{throw Error('offline')};await vm.runInContext('pollStatus()',context);
  assert.equal(ids.get('measurementClock').textContent,replacement.clock_unavailable);
  sandbox.fetch=clockFetch;await vm.runInContext('pollStatus()',context);
  assert.equal(ids.get('measurementClock').textContent,'Clock '+new Date(status.unix_ms).toLocaleString('en'));
  // A stalled request must expire the clock even before fetch rejects.
  let resolveStatus;
  sandbox.fetch=()=>new Promise(resolve=>{resolveStatus=resolve});
  const pendingStatus=vm.runInContext('pollStatus()',context);
  performanceNow+=3001;intervals[0]();
  assert.equal(ids.get('measurementClock').textContent,replacement.clock_unavailable);
  status={...status,unix_ms:status.unix_ms+7000};
  resolveStatus({ok:true,json:async()=>status});await pendingStatus;
  assert.equal(ids.get('measurementClock').textContent,'Clock '+new Date(status.unix_ms).toLocaleString('en'));
  sandbox.fetch=clockFetch;
  const synchronizedStatus=status;
  status={mounting:true};await vm.runInContext('pollStatus()',context);
  performanceNow+=3001;intervals[0]();
  assert.equal(ids.get('clock').textContent,replacement.clock_unavailable);
  status={...synchronizedStatus,synced:false};await vm.runInContext('pollStatus()',context);
  assert.equal(ids.get('clock').textContent,replacement.unsynced);
  performanceNow+=3001;intervals[0]();
  assert.equal(ids.get('clock').textContent,replacement.clock_unavailable);
  status=synchronizedStatus;await vm.runInContext('pollStatus()',context);
  vm.runInContext('clearErrors()',context);
  await ids.get('time').onclick();assert(commands.some(url=>/^\/api\/command\?do=time&ms=\d+$/.test(url)));
  ids.get('pause').onclick();assert.equal(ids.get('pause').textContent,replacement.resume);
  ids.get('pause').onclick();assert(drawLabels.includes(replacement.unit));assert(drawLabels.includes(replacement.now));
  await ids.get('manage').onclick();
  assert.equal(sandbox.window.location.href,'/files');
  assert.equal(commands.some(url=>url.includes('do=stop')),false);
  await vm.runInContext('loadFiles(0)',context);
  assert.equal(ids.get('fileStatus').textContent,'');
  const row=ids.get('fileRows').children[0];assert.equal(row.children[2].textContent,replacement.unsynced);
  assert.equal(ids.get('fileRows').children[1].children[2].textContent,new Date(Date.UTC(2026,11,14,19,30,0)).toLocaleString('en'));
  assert.equal(ids.get('fileRows').children[2].children[2].textContent,new Date(1700000000000).toLocaleString('en'));
  ids.get('fileFolder').value='logs';await ids.get('fileFolder').onchange();
  await new Promise(resolve=>setImmediate(resolve));
  assert(requests.includes('/api/files?offset=0&folder=logs'));
  assert.equal(ids.get('fileRows').children[0].children[1].textContent,'boot_ab123456_1234.log');
  assert.equal(ids.get('fileRows').children[0].children[0].children[0].disabled,true);
  const secondLog=ids.get('fileRows').children[1];
  assert.equal(secondLog.children[4].children[0].href,'/api/download?name=boot_cd789012_5678.log&folder=logs');
  secondLog.children[0].children[0].checked=true;secondLog.children[0].children[0].onchange();
  await ids.get('downloadSelected').onclick();
  assert.equal(ids.get('downloadSelectionForm').action,'/api/download?folder=logs');
  assert.equal(ids.get('downloadNames').value,'boot_cd789012_5678.log');
  await clickDelete(ids.get('deleteSelected'));
  assert(commands.includes('/api/command?do=delete&name=boot_cd789012_5678.log&folder=logs'));
  ids.get('fileFolder').value='recordings';await ids.get('fileFolder').onchange();
  await new Promise(resolve=>setImmediate(resolve));
  const normalFetch=sandbox.fetch;
  async function clickDelete(button){
    const operation=button.onclick();await Promise.resolve();
    assert.equal(ids.get('deleteDialog').hidden,false);
    ids.get('confirmDeletion').onclick();
    await operation;
  }
  const firstBox=ids.get('fileRows').children[0].children[0].children[0];
  assert.equal(firstBox['aria-label'],'Localized select file unsynced_test.csv');
  assert.equal(ids.get('downloadSelected').disabled,true);
  firstBox.checked=true;firstBox.onchange();
  assert.equal(ids.get('selectionCount').textContent,'Localized selected count 1');
  assert.equal(ids.get('selectAll').indeterminate,true);
  ids.get('selectAll').checked=true;ids.get('selectAll').onchange();
  assert.equal(ids.get('selectionCount').textContent,'Localized selected count 2');
  assert.equal(ids.get('fileRows').children[2].children[0].children[0].disabled,true);
  await ids.get('downloadSelected').onclick();
  assert.equal(ids.get('downloadSelectionForm').submitted,true);
  assert.equal(ids.get('downloadNames').value,'unsynced_test.csv,2026-12-14_19-30-00_s1_0.csv');
  assert.equal(ids.get('fileStatus').textContent,replacement.download_archive);
  ids.get('downloadFrame').contentDocument={body:{textContent:JSON.stringify({error:'sd_error'})}};
  ids.get('downloadFrame').onload();assert.equal(ids.get('filesError').textContent,replacement.sd_error);
  await clickDelete(ids.get('deleteSelected'));
  assert(commands.filter(url=>url.includes('do=delete')).length>=2);
  sandbox.fetch=async url=>url.includes('do=delete')&&url.includes('2026-12-14')
    ?{ok:false,json:async()=>({error:'invalid_file'})}:normalFetch(url);
  ids.get('selectAll').checked=true;ids.get('selectAll').onchange();
  await clickDelete(ids.get('deleteSelected'));
  assert.equal(ids.get('fileStatus').textContent,'Localized deleted 1, failed 1');
  assert.equal(ids.get('filesError').textContent,replacement.invalid_file);
  assert.equal(ids.get('deleteSelected').disabled,true);
  sandbox.fetch=normalFetch;
  ids.get('selectAll').checked=true;ids.get('selectAll').onchange();await clickDelete(ids.get('deleteSelected'));
  assert.equal(ids.get('fileStatus').textContent,'Localized deleted 2, failed 0');
  assert.equal(ids.get('filesError').textContent,'');
  assert(!commands.some(url=>url.includes('name=legacy.csv')));
  ids.get('selectAll').checked=true;ids.get('selectAll').onchange();await vm.runInContext('loadFiles(32)',context);
  assert.equal(ids.get('selectionCount').textContent,'Localized selected count 0');
  await vm.runInContext('loadFiles(0)',context);
  // Single-file deletion uses the direct command path.
  const beforeSingle=commands.filter(url=>url.includes('do=delete')).length;
  await clickDelete(ids.get('fileRows').children[0].children[4].children.at(-1));
  assert.equal(commands.filter(url=>url.includes('do=delete')).length,beforeSingle+1);
  assert.equal(commands.at(-1),'/api/command?do=delete&name=unsynced_test.csv');
  assert.equal(ids.get('refresh').disabled,false);
  // Daily archives display the closing day in the catalog locale, independent
  // of the browser time zone, and retain the original filename for downloads.
  sandbox.fetch=async()=>({ok:true,json:async()=>({files:[{name:'2026-12-24.tar',size:2048,unix_s:1798156800,active:false}],next:0})});
  for(const locale of ['de-DE','en-US']){
    vm.runInContext(`L.locale=${JSON.stringify(locale)}`,context);
    await ids.get('refresh').onclick();
    const archiveRow=ids.get('fileRows').children[0];
    assert.equal(archiveRow.children[2].textContent,new Date(Date.UTC(2026,11,24)).toLocaleDateString(locale,{timeZone:'UTC'}));
    assert.equal(archiveRow.children[0].children[0]['aria-label'],'Localized select file 2026-12-24.tar');
    assert.equal(archiveRow.children[4].children[0].textContent,vm.runInContext("t('download')",context));
    assert.equal(archiveRow.children[4].children[0].href,'/api/download?name=2026-12-24.tar');
  }
  vm.runInContext("L.locale='en'",context);
  sandbox.fetch=async()=>({ok:true,json:async()=>({files:[],next:0})});
  await ids.get('refresh').onclick();
  assert.equal(ids.get('fileRows').children.length,0);
  assert.equal(ids.get('fileStatus').textContent,replacement.files_empty);
  sandbox.fetch=async()=>({ok:false,json:async()=>({error:'sd_error'})});
  await ids.get('refresh').onclick();
  assert.equal(ids.get('fileStatus').textContent,replacement.sd_error);
  assert.equal(ids.get('error').textContent,replacement.sd_error);
  sandbox.fetch=normalFetch;await ids.get('refresh').onclick();
  assert.equal(ids.get('fileRows').children.length,3);
  assert.equal(ids.get('fileStatus').textContent,'');
  vm.runInContext('showError(new Error("network detail"))',context);assert.equal(ids.get('error').textContent,'External detail: network detail');
  assert.equal(ids.get('error').textContent,'External detail: network detail');
  vm.runInContext('showError({message:"localized failure",localized:true})',context);assert.equal(ids.get('error').textContent,'localized failure');
  sandbox.fetch=async()=>({ok:false,json:async()=>({error:'invalid_file'})});
  await vm.runInContext('api("/broken").catch(showError)',context);assert.equal(ids.get('error').textContent,replacement.invalid_file);
  sandbox.fetch=async()=>({ok:false,json:async()=>({error:'unknown_protocol_error'})});
  await vm.runInContext('api("/broken").catch(showError)',context);assert.equal(ids.get('error').textContent,replacement.request_error);
  // Dynamic keys and named placeholders must fail before a broken resource is embedded.
  fs.writeFileSync(catalogFile,translated.replace(/^resume\s*=.*\r?\n/m,''));
  assert.throws(generate,/Missing dynamic web language key: resume/);
  fs.writeFileSync(catalogFile,translated.replace(/^storage\s*=.*$/m,'storage = Broken {unknown}'));
  assert.throws(generate,/Unknown web language placeholder in storage/);
  fs.writeFileSync(catalogFile,translated.replace(/^wifi_save_error\s*=.*\r?\n/m,''));
  assert.throws(generate,/Missing dynamic web language key: wifi_save_error/);
  fs.writeFileSync(catalogFile,translated.replace(/^wifi_connected\s*=.*$/m,'wifi_connected = Broken {unknown}'));
  assert.throws(generate,/Unknown web language placeholder in wifi_connected/);
  fs.writeFileSync(catalogFile,translated);generate();
  const statusIds=new Map([...html.matchAll(/\bid="([^"]+)"/g)].map(m=>[m[1],new Element()]));
  const statusRequests=[],wifiPosts=[],statusCommands=[];
  status={...status,recording:false,synced:true,sample_rate_hz:800};
  let filterSettings={filter_hz:10,record_interval_samples:1};
  let wifi={mode:'ap',ssid:'Saved network',connecting:false,connected:false,ip:'',error:''};
  let networks={scanning:false,ssids:[]};
  let wifiPostError=null,wifiFetchError=null;
  const statusSandbox={...sandbox,window:{devicePixelRatio:1,location:{pathname:'/status'}},
    document:{...sandbox.document,getElementById:id=>statusIds.get(id)},
    fetch:async(url,options={})=>{
      statusRequests.push(url);
      if(url.startsWith('/api/wifi')){
        if(wifiFetchError)throw wifiFetchError;
        if(options.method==='POST'){
          wifiPosts.push({url,...options});
          return {ok:!wifiPostError,json:async()=>wifiPostError?{error:wifiPostError}:{ok:true}};
        }
        return {ok:true,json:async()=>({wifi,networks})};
      }
      if(url==='/api/settings')return {ok:true,json:async()=>filterSettings};
      if(url.startsWith('/api/command')){
        statusCommands.push(url);
        return {ok:true,json:async()=>({ok:true})};
      }
      return {ok:true,json:async()=>status};
    }};
  const statusContext=vm.createContext(statusSandbox);vm.runInContext(script,statusContext);
  for(let i=0;i<5;i++)await new Promise(resolve=>setImmediate(resolve));
  assert.equal(statusIds.get('statusPage').hidden,false);
  assert.equal(statusIds.get('measurementPage').hidden,true);
  assert.equal(statusIds.get('filesPage').hidden,true);
  assert.match(statusIds.get('sd').textContent,/^Storage Storage ready/);
  assert.equal(statusIds.get('filterCutoff').value,'10');
  assert.equal(statusIds.get('saveFilter').disabled,true);
  assert.equal(statusIds.get('recordInterval').value,'1');
  assert.equal(statusIds.get('saveRecordInterval').disabled,true);
  assert.equal(statusIds.get('samplePeriod').textContent,replacement.sample_period.replace('{period}','1.25').replace('{rate}','800'));
  assert.equal(statusIds.get('recordIntervalPeriod').textContent,replacement.record_interval_period.replace('{period}','1.25').replace('{rate}','800'));
  for(const key of ['filter_cutoff','filter_save','filter_hint','record_interval','record_interval_save','record_interval_hint'])
    assert.equal(staticLabels.find(e=>e.dataset.i18n===key).textContent,replacement[key]);
  statusIds.get('filterCutoff').value='1001';statusIds.get('filterCutoff').oninput();
  assert.equal(statusIds.get('saveFilter').disabled,true);
  statusIds.get('filterCutoff').value='0';statusIds.get('filterCutoff').oninput();
  assert.equal(statusIds.get('saveFilter').disabled,false);
  await statusIds.get('saveFilter').onclick();
  assert.equal(statusCommands.at(-1),'/api/command?do=filter&filter_hz=0');
  assert.equal(statusIds.get('filterStatus').textContent,replacement.filter_saved);
  statusIds.get('recordInterval').value='0';statusIds.get('recordInterval').oninput();
  assert.equal(statusIds.get('saveRecordInterval').disabled,true);
  statusIds.get('recordInterval').value='1001';statusIds.get('recordInterval').oninput();
  assert.equal(statusIds.get('saveRecordInterval').disabled,true);
  statusIds.get('recordInterval').value='3';statusIds.get('recordInterval').oninput();
  assert.equal(statusIds.get('saveRecordInterval').disabled,false);
  assert.equal(statusIds.get('recordIntervalPeriod').textContent,replacement.record_interval_period.replace('{period}','3.75').replace('{rate}','266.6667'));
  await statusIds.get('saveRecordInterval').onclick();
  assert.equal(statusCommands.at(-1),'/api/command?do=record_interval&interval_samples=3');
  assert.equal(statusIds.get('recordIntervalStatus').textContent,replacement.record_interval_saved);
  statusIds.get('filterCutoff').value='5';statusIds.get('filterCutoff').oninput();
  assert.equal(statusIds.get('saveFilter').disabled,false);
  statusIds.get('recordInterval').value='4';statusIds.get('recordInterval').oninput();
  assert.equal(statusIds.get('saveRecordInterval').disabled,false);
  status={...status,recording:true};await vm.runInContext('pollStatus()',statusContext);
  assert.equal(statusIds.get('saveFilter').disabled,true);
  assert.equal(statusIds.get('saveRecordInterval').disabled,true);
  status={...status,recording:false};await vm.runInContext('pollStatus()',statusContext);
  assert.equal(statusIds.get('saveFilter').disabled,false);
  assert.equal(statusIds.get('saveRecordInterval').disabled,false);
  vm.runInContext('showError({message:"localized status failure",localized:true})',statusContext);
  assert.equal(statusIds.get('error').textContent,'localized status failure');
  assert(statusRequests.includes('/api/status'));
  assert(statusRequests.includes('/api/wifi'));
  assert(!statusRequests.some(url=>url.startsWith('/api/live')));
  assert.equal(statusIds.get('wifiMode').value,'ap');
  assert.equal(statusIds.get('wifiClientFields').hidden,true);
  assert.equal(statusIds.get('wifiApply').textContent,replacement.wifi_apply);
  assert.equal(statusIds.get('wifiApply').disabled,false);
  assert.equal(statusIds.get('wifiState').textContent,replacement.wifi_ap_active);
  assert.equal(statusIds.get('wifiSsid').value,'Saved network');
  for(const key of ['wifi_mode','wifi_ap','wifi_client','wifi_ssid','wifi_password'])
    assert.equal(staticLabels.find(e=>e.dataset.i18n===key).textContent,replacement[key]);
  assert.match(html,/id="wifiError"[^>]*role="alert"[^>]*color:#ffb7a9/);
  assert.match(html,/id="wifiPassword"[^>]*type="password"/);
  statusIds.get('wifiMode').value='client';statusIds.get('wifiMode').onchange();
  await new Promise(resolve=>setImmediate(resolve));
  assert.equal(statusIds.get('wifiClientFields').hidden,false);
  assert.equal(statusIds.get('wifiApply').textContent,replacement.wifi_connect);
  assert.equal(statusIds.get('wifiScan').textContent,replacement.wifi_scanning);
  assert.equal(statusIds.get('wifiApply').disabled,true);
  assert.equal(wifiPosts.at(-1).url,'/api/wifi/scan');
  assert.equal(wifiPosts.at(-1).headers['X-Accelerometer'],'1');
  networks={scanning:false,ssids:['Home & <network> / ü','Home & <network> / ü','Guest']};
  await vm.runInContext('pollWifi()',statusContext);
  assert.equal(statusIds.get('wifiMode').value,'client'); // Polling preserves an unsubmitted choice.
  assert.equal(statusIds.get('wifiApply').disabled,false);
  assert.equal(statusIds.get('wifiScan').textContent,replacement.wifi_scan);
  assert.deepEqual(statusIds.get('wifiSsid').children.map(o=>o.text),['Saved network','Home & <network> / ü','Guest']);
  const networkName='Home & <network> / ü',password='p&+=?# word';
  statusIds.get('wifiSsid').value=networkName;statusIds.get('wifiSsid').onchange();
  statusIds.get('wifiPassword').value=password;statusIds.get('wifiPassword').oninput();
  await statusIds.get('wifiApply').onclick();
  const post=wifiPosts.at(-1);
  assert.equal(post.url,'/api/wifi');
  assert.equal(post.method,'POST');
  assert.equal(post.headers['Content-Type'],'application/x-www-form-urlencoded');
  assert.equal(new URLSearchParams(post.body).get('ssid'),networkName);
  assert.equal(new URLSearchParams(post.body).get('password'),password);
  assert(!post.url.includes(password)&&!post.url.includes('password='));
  assert.equal(statusIds.get('wifiPassword').value,'');
  assert.equal(statusIds.get('wifiState').textContent,replacement.wifi_switching);
  assert.equal(statusIds.get('wifiApply').disabled,true);
  wifi={...wifi,mode:'client',ssid:networkName,connecting:true};
  await vm.runInContext('pollWifi()',statusContext);
  assert.equal(statusIds.get('wifiState').textContent,replacement.wifi_connecting);
  assert.equal(statusIds.get('wifiMode').disabled,true);
  assert.equal(statusIds.get('wifiScan').disabled,true);
  wifi={...wifi,mode:'ap',connecting:false,error:'wifi_connect_error'};
  await vm.runInContext('pollWifi()',statusContext);
  assert.equal(statusIds.get('wifiMode').value,'ap');
  assert.equal(statusIds.get('wifiClientFields').hidden,true);
  assert.equal(statusIds.get('wifiError').textContent,replacement.wifi_connect_error);
  assert.equal(statusIds.get('wifiApply').disabled,false);
  wifi={...wifi,mode:'client',connected:true,ip:'192.168.1.25',error:''};
  await vm.runInContext('pollWifi()',statusContext);
  assert.equal(statusIds.get('wifiState').textContent,replacement.wifi_connected.replace('{ssid}',networkName).replace('{ip}',wifi.ip));
  assert.equal(statusIds.get('wifiError').textContent,'');
  for(const key of ['wifi_save_error','wifi_settings_error','wifi_scan_error','wifi_ap_error']){
    wifi={...wifi,error:key};await vm.runInContext('pollWifi()',statusContext);
    assert.equal(statusIds.get('wifiError').textContent,replacement[key]);
  }
  wifi={...wifi,error:'unknown_wifi_protocol_error'};await vm.runInContext('pollWifi()',statusContext);
  assert.equal(statusIds.get('wifiError').textContent,replacement.request_error);
  wifiPostError='wifi_save_error';await statusIds.get('wifiApply').onclick();
  assert.equal(statusIds.get('wifiError').textContent,replacement.wifi_save_error);
  wifiPostError=null;wifiFetchError=Error('wireless transport detail');
  await statusIds.get('wifiScan').onclick();
  assert.equal(statusIds.get('wifiError').textContent,'External detail: wireless transport detail');
  await vm.runInContext('pollWifi()',statusContext);
  assert.equal(statusIds.get('wifiState').textContent,replacement.wifi_unreachable);
  assert.equal(statusIds.get('wifiError').textContent,'External detail: wireless transport detail');
  wifiFetchError=null;wifi={...wifi,error:''};
  await vm.runInContext('pollWifi()',statusContext);
  assert.equal(statusIds.get('wifiState').textContent,replacement.wifi_connected.replace('{ssid}',networkName).replace('{ip}',wifi.ip));
  assert.equal(statusIds.get('wifiError').textContent,'');
  const fileIds=new Map([...html.matchAll(/\bid="([^"]+)"/g)].map(m=>[m[1],new Element()]));
  const fileRequests=[];
  const fileSandbox={...sandbox,window:{devicePixelRatio:1,location:{pathname:'/files'}},
    document:{...sandbox.document,getElementById:id=>fileIds.get(id)},
    fetch:async url=>{fileRequests.push(url);return {ok:true,json:async()=>({files:[],next:0})}}};
  const fileContext=vm.createContext(fileSandbox);vm.runInContext(script,fileContext);
  for(let i=0;i<5;i++)await new Promise(resolve=>setImmediate(resolve));
  assert.equal(fileIds.get('filesPage').hidden,false);
  assert.equal(fileIds.get('measurementPage').hidden,true);
  assert.equal(fileIds.get('statusPage').hidden,true);
  assert.equal(fileSandbox.document.title,replacement.files);
  assert.equal(fileIds.get('fileStatus').textContent,replacement.files_empty);
  assert.deepEqual(fileRequests,['/api/files?offset=0']);
  await fileIds.get('filesBack').onclick();assert.equal(fileSandbox.window.location.href,'/');
  fileSandbox.fetch=async()=>({ok:false,json:async()=>({error:'sd_error'})});
  await fileIds.get('refresh').onclick();assert.equal(fileIds.get('filesError').textContent,replacement.sd_error);
  fileSandbox.fetch=async()=>({ok:true,json:async()=>({files:[],next:0})});
  await fileIds.get('refresh').onclick();assert.equal(fileIds.get('filesError').textContent,'');
  return {passed:true,fixture,checks:'localized labels and long navigation links, separate measurement/status views, Wi-Fi mode/scan/connect/error controls, encoded secret POST body, status-only polling, sensor titles, dynamic states, clock, chart labels, file confirmation, mirrored errors, dynamic-key and placeholder rejection'};
}
