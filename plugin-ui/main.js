import { App } from '@modelcontextprotocol/ext-apps';
const app = new App({name:'繁體中文控制台',version:'0.2.2'},{},{autoResize:true});
const $=id=>document.getElementById(id);
function render(r){
 const s=r?.structuredContent;
 if(!s)return;
 $('message').textContent=s.message??'尚無資料';
 if(s.state==='queued')return;
 $('version').textContent=s.version??'待檢查';
 $('count').textContent=Number(s.dictionaryCount??0).toLocaleString();
 $('automatic').textContent=s.automatic?'已啟用':'已暫停';
 $('checked').textContent=s.checkedAt?new Date(s.checkedAt).toLocaleString('zh-TW'):'尚未檢查';
}
let busy=false;
async function call(name,args={}){
 if(busy)return;busy=true;document.querySelectorAll('button,input').forEach(x=>x.disabled=true);
 try{const r=await app.callServerTool({name,arguments:args});if(r.isError)throw new Error(r.content?.find(x=>x.type==='text')?.text??'操作失敗');render(r);}
 catch(e){$('message').textContent='操作未完成：'+e.message;}
 finally{busy=false;document.querySelectorAll('button,input').forEach(x=>x.disabled=false);}
}
$('refresh').onclick=()=>call('zh_status');
$('apply').onclick=()=>call('zh_action',{action:'apply'});
$('pause').onclick=()=>call('zh_action',{action:'pause'});
$('restore').onclick=()=>{$('confirm').hidden=false;};
$('cancel').onclick=()=>{$('confirm').hidden=true;};
$('yes').onclick=()=>{$('confirm').hidden=true;call('zh_action',{action:'restore'});};
$('file').onchange=async e=>{const f=e.target.files?.[0];if(!f)return;if(f.size>10485760){$('message').textContent='字典不可超過 10 MB。';return;}try{const text=await f.text();JSON.parse(text);await call('zh_action',{action:'import',dictionary:text});}catch{$('message').textContent='請選擇有效的 JSON 字典檔。';}e.target.value='';};
app.ontoolresult=render;
await app.connect();await call('zh_status');

setInterval(()=>{if(document.visibilityState!=="hidden")call("zh_status");},10000);
