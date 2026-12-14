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
  for (const file of ['Prepare-Firmware.ps1','BoardConfig.ini','WebUi.html'])
    fs.copyFileSync(path.join(root, 'Accelerometer/Firmware', file), path.join(firmware, file));
  const catalogFile = path.join(fixture, 'INI/Language.ini');
  const original = fs.readFileSync(path.join(root, 'INI/Language.ini'), 'utf8');
  const start = original.indexOf('[AccelerometerWeb]');
  const replacement = {
    title:'Localized title with deliberately longer wording', start:'Localized start with deliberately longer wording',
    resume:'Localized resume', storage:'Storage {status} / {free} / {used} / {total}',
    state:'State {state} {path} {sensors}', loss:'Loss {lost} {fifo} {live}',
    clock:'Clock {time}', unsynced:'No synchronized clock', sd_ready:'Storage ready',
    recording:'Recording active', sensor_vl:'Localized front left sensor with longer wording',
    axis_x:'Localized X', unit:'Localized unit', now:'Localized current time label',
    confirm_delete:'Confirm deletion of {name}?', external_error:'External detail: {error}',
    invalid_file:'Localized missing file failure',request_error:'Localized unknown request failure',
    file_date:'Localized recording start date',
    status_link:'Localized navigation to detailed device status and information',
    measurements_link:'Localized navigation back to the live measurement interface'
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
  const drawLabels=[],intervals=[],commands=[]; let confirmText='';
  class Element {
    constructor(tag='div'){this.tag=tag;this.children=[];this.textContent='';this.value='';this.checked=true;this.clientWidth=640;this.hidden=true;this.dataset={}}
    append(...children){this.children.push(...children)}
    replaceChildren(...children){this.children=children}
    setAttribute(){}
    add(option){this.children.push(option)}
    getContext(){return {scale(){},beginPath(){},moveTo(){},lineTo(){},stroke(){},fillText(value){drawLabels.push(value)}}}
  }
  const ids=new Map([...html.matchAll(/\bid="([^"]+)"/g)].map(m=>[m[1],new Element()]));
  const staticLabels=[...html.matchAll(/data-i18n="([^"]+)"/g)].map(m=>{const e=new Element();e.dataset.i18n=m[1];return e});
  let status={sd:'sd_ready',state:'recording',recording:true,path:'/recordings/test.csv',total:1000000,used:1000,lost:3,fifo:4,sensors:15,synced:false,unix_ms:1700000000000};
  const sandbox={document:{title:'',documentElement:{},getElementById:id=>ids.get(id),querySelectorAll:()=>staticLabels,createElement:tag=>new Element(tag)},
    window:{devicePixelRatio:1,location:{pathname:'/'}},Option:function(text,value){this.text=text;this.value=value},ResizeObserver:class{observe(){}},
    performance:{now:()=>1000},setTimeout(){},setInterval:fn=>intervals.push(fn),
    confirm:text=>{confirmText=text;return false},fetch:async(url)=>{
      let data={};
      if(url.startsWith('/api/status'))data=status;
      if(url.startsWith('/api/live'))data={next:0,gap:false,samples:[]};
      if(url.startsWith('/api/files'))data={next:0,files:[
        {name:'unsynced_test.csv',size:10,unix_s:0,active:false},
        {name:'2026-12-14_19-30-00_s1_0.csv',size:10,unix_s:0,active:false},
        {name:'legacy.csv',size:10,unix_s:1700000000,active:false}
      ]};
      if(url.startsWith('/api/command'))commands.push(url);
      return {ok:true,json:async()=>data};
    }};
  const context=vm.createContext(sandbox);vm.runInContext(script,context);
  for(let i=0;i<5;i++)await new Promise(resolve=>setImmediate(resolve));
  assert.equal(sandbox.document.title,replacement.title);
  assert.equal(ids.get('statusPage').hidden,true);
  assert.equal(ids.get('measurementPage').hidden,false);
  assert.equal(staticLabels.find(e=>e.dataset.i18n==='start').textContent,replacement.start);
  assert.equal(staticLabels.find(e=>e.dataset.i18n==='file_date').textContent,replacement.file_date);
  assert.equal(staticLabels.find(e=>e.dataset.i18n==='status_link').textContent,replacement.status_link);
  assert.equal(staticLabels.find(e=>e.dataset.i18n==='measurements_link').textContent,replacement.measurements_link);
  assert.match(html, /id="statusLink" href="\/status"/);
  assert.match(html, /id="measurementsLink" href="\/"/);
  assert.equal(ids.get('charts').children[0].children[0].textContent,replacement.sensor_vl);
  assert.equal(ids.get('state').textContent,'State Recording active /recordings/test.csv 1111');
  assert.match(ids.get('sd').textContent,/^Storage Storage ready/);
  assert.equal(ids.get('loss').textContent,'Loss 3 4 0');
  intervals[0]();assert.equal(ids.get('clock').textContent,replacement.unsynced);
  status={...status,synced:true};await vm.runInContext('pollStatus()',context);intervals[0]();
  assert.match(ids.get('clock').textContent,/^Clock /);
  ids.get('pause').onclick();assert.equal(ids.get('pause').textContent,replacement.resume);
  ids.get('pause').onclick();assert(drawLabels.includes(replacement.unit));assert(drawLabels.includes(replacement.now));
  await vm.runInContext('loadFiles(0)',context);
  const row=ids.get('fileRows').children[0];assert.equal(row.children[1].textContent,replacement.unsynced);
  assert.equal(ids.get('fileRows').children[1].children[1].textContent,new Date(Date.UTC(2026,11,14,19,30,0)).toLocaleString());
  assert.equal(ids.get('fileRows').children[2].children[1].textContent,new Date(1700000000000).toLocaleString());
  await row.children[3].children.at(-1).onclick();assert.equal(confirmText,'Confirm deletion of unsynced_test.csv?');
  vm.runInContext('showError(new Error("network detail"))',context);assert.equal(ids.get('error').textContent,'External detail: network detail');
  assert.equal(ids.get('measurementError').textContent,'External detail: network detail');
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
  fs.writeFileSync(catalogFile,translated);generate();
  const statusIds=new Map([...html.matchAll(/\bid="([^"]+)"/g)].map(m=>[m[1],new Element()]));
  const requests=[];
  const statusSandbox={...sandbox,window:{devicePixelRatio:1,location:{pathname:'/status'}},
    document:{...sandbox.document,getElementById:id=>statusIds.get(id)},
    fetch:async url=>{requests.push(url);return {ok:true,json:async()=>status}}};
  const statusContext=vm.createContext(statusSandbox);vm.runInContext(script,statusContext);
  for(let i=0;i<5;i++)await new Promise(resolve=>setImmediate(resolve));
  assert.equal(statusIds.get('statusPage').hidden,false);
  assert.equal(statusIds.get('measurementPage').hidden,true);
  assert.match(statusIds.get('sd').textContent,/^Storage Storage ready/);
  vm.runInContext('showError({message:"localized status failure",localized:true})',statusContext);
  assert.equal(statusIds.get('error').textContent,'localized status failure');
  assert(requests.includes('/api/status'));
  assert(!requests.some(url=>url.startsWith('/api/live')));
  return {passed:true,fixture,checks:'localized labels and long navigation links, separate measurement/status views, status-only polling, sensor titles, dynamic states, clock, chart labels, file confirmation, mirrored errors, dynamic-key and placeholder rejection'};
}
