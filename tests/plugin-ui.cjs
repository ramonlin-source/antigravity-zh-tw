const {chromium}=require('../plugin-ui/node_modules/playwright');const path=require('path');const root=path.resolve(__dirname,'..');const fs=require('fs');const assert=require('assert');
(async()=>{
 const browser=await chromium.launch({...(process.env.CHROMIUM_PATH?{executablePath:process.env.CHROMIUM_PATH}:{}),headless:true,args:['--no-sandbox']});const page=await browser.newPage();const errors=[];page.on('pageerror',e=>errors.push(e.message));
 await page.setContent('<iframe title="控制台" style="width:900px;height:900px"></iframe>');
 await page.evaluate(()=>{
  window.calls=[];
  window.addEventListener('message',e=>{
   const m=e.data;if(!m||m.jsonrpc!=='2.0'||m.id===undefined)return;
   let result={};
   if(m.method==='ui/initialize')result={protocolVersion:m.params.protocolVersion,hostInfo:{name:'test-host',version:'1'},hostCapabilities:{serverTools:{}},hostContext:{theme:'dark',displayMode:'inline'}};
   else if(m.method==='tools/call'){
    window.calls.push(m.params);
    result=m.params.name==='zh_status'?{content:[],structuredContent:{state:'managed',version:'2.39.0',message:'已套用 <script>不執行</script>',dictionaryCount:3660,automatic:true,checkedAt:new Date().toISOString()}}:{content:[],structuredContent:{state:'queued',message:'已排程，關閉後處理'}};
   }
   e.source.postMessage({jsonrpc:'2.0',id:m.id,result},'*');
  });
 });
 await page.locator('iframe').evaluate((f,html)=>f.srcdoc=html,fs.readFileSync(path.join(root,'plugin-ui/control.html'),'utf8'));
 const frame=page.frameLocator('iframe');await frame.locator('#count').filter({hasText:'3,660'}).waitFor();
 await frame.locator('#apply').click();await frame.locator('#message').filter({hasText:'已排程'}).waitFor();
 await frame.locator('#restore').click();assert(await frame.locator('#confirm').isVisible());
 let calls=await page.evaluate(()=>window.calls);assert.equal(calls.filter(x=>x.arguments.action==='restore').length,0);
 await frame.locator('#cancel').click();assert(!(await frame.locator('#confirm').isVisible()));
 await frame.locator('#restore').click();await frame.locator('#yes').click();await page.waitForFunction(()=>window.calls.some(x=>x.arguments.action==='restore'));
 await frame.locator('#file').setInputFiles({name:'dictionary.json',mimeType:'application/json',buffer:Buffer.from('{"Settings":"設定"}')});
 await page.waitForFunction(()=>window.calls.some(x=>x.arguments.action==='import'));
 await frame.locator('#pause').click();await page.waitForFunction(()=>window.calls.some(x=>x.arguments.action==='pause'));
 await frame.locator('#refresh').click();await frame.locator('#message').filter({hasText:'不執行'}).waitFor();
 assert.equal(await frame.locator('#message script').count(),0);assert.deepEqual(errors,[]);
 await page.setViewportSize({width:430,height:850});await page.locator('iframe').evaluate(f=>f.style.width='380px');
 await page.screenshot({path:path.join(root,'tests/artifacts/plugin-control.png')});
 await browser.close();console.log('PASS MCP App SDK handshake, status, apply/pause, restore confirmation, JSON import, safe text rendering, narrow layout');
})().catch(e=>{console.error(e);process.exit(1)});
