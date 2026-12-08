// Run after Core tests with AGZH_TEST_ARTIFACTS=tests/artifacts.
const fs = require('fs'), vm = require('vm'), assert = require('assert/strict');
const { chromium } = require('playwright');
const base = require('path').join(__dirname, 'artifacts');
const source = fs.readFileSync(base + '/patched-utils.js', 'utf8');
const renderer = fs.readFileSync(base + '/renderer.js', 'utf8');
const literalTokens = "$& $` $' </script> ` ${value}";
const dictionary = JSON.stringify({...JSON.parse(fs.readFileSync(base + '/dictionary.json', 'utf8')), 'Replacement tokens': literalTokens, 'Quoted payload': "');window.unwantedExecution=true;//"});
let onReady, delivered;
const contents = {
  on(event, callback) { assert.equal(event, 'dom-ready'); onReady = callback; },
  getURL() { return 'https://127.0.0.1:45678/'; },
  async executeJavaScriptInIsolatedWorld(id, scripts) { assert.equal(id, 1002); delivered = scripts[0].code; }
};
const sandbox = { URL, console, hubWindows: new Set(), getHubWebContents() { return contents; },
  require(name) { assert.equal(name, 'fs'); return { readFileSync(path) { return path.endsWith('.json') ? dictionary : renderer; } }; }
};
vm.runInNewContext(source, sandbox); sandbox.createWindow('https://127.0.0.1:45678/'); onReady();
assert(delivered && !delivered.includes('__AGZH_TRANSLATIONS__'));
new vm.Script(delivered);
const html = `<!doctype html><html><body>
<button id="new">New Conversation</button><h1 id="greeting">Welcome back, Example. Where should we pick up?</h1>
<h2 id="models">Models</h2><button id="update">Restart to Update</button><p id="progress">Step 2 of 5</p>
<div data-testid="agent-message-bubble"><p id="answer">New Conversation</p></div>
<div data-testid="conversation-list-sidebar"><p id="title">Settings</p></div>
<div contenteditable="true" id="editor">General</div><input id="input" value="Models" placeholder="Search...">
<select id="select"><option value="auto">Auto</option></select><pre id="code">New Conversation</pre>
<div id="literal">Replacement tokens</div><div id="quoted">Quoted payload</div><div id="shadow-host"></div><script src="/original.js"></script></body></html>`;
(async () => {
  const options = {headless:true, args:process.platform==='linux'?['--no-sandbox']:[]};
  if (process.env.AGZH_CHROMIUM) options.executablePath=process.env.AGZH_CHROMIUM;
  else if (fs.existsSync('/usr/bin/chromium')) options.executablePath='/usr/bin/chromium';
  const browser = await chromium.launch(options);
  try {
    const page = await browser.newPage(); const errors = []; page.on('pageerror', e => errors.push(e.message));
    await page.route('**/*', route => {
      const path = new URL(route.request().url()).pathname;
      if (path === '/original.js') return route.fulfill({contentType:'application/javascript', body:`window.originalStarted=true;fetch('/api',{method:'POST',body:JSON.stringify({value:'auto',title:'Settings'})}).then(r=>r.json()).then(v=>window.apiResult=v);`});
      if (path === '/api') return route.fulfill({contentType:'application/json',body:route.request().postData()});
      return route.fulfill({contentType:'text/html',body:html});
    });
    await page.addInitScript({content:delivered}); await page.goto('https://127.0.0.1:45678/');
    await page.waitForFunction(() => document.getElementById('new').textContent === '新增對話');
    assert.equal(await page.locator('#greeting').textContent(), '歡迎回來，Example。我們從哪裡繼續？');
    assert.equal(await page.locator('#literal').textContent(), literalTokens);
    assert.equal(await page.locator('#quoted').textContent(), "');window.unwantedExecution=true;//");
    assert.equal(await page.evaluate(() => window.unwantedExecution), undefined);
    assert.equal(await page.locator('#progress').textContent(), '第 2 步，共 5 步');
    assert.equal(await page.locator('#update').textContent(), '重新啟動以更新');
    assert.equal(await page.locator('#models').textContent(), '模型');
    assert.equal(await page.locator('#answer').textContent(), 'New Conversation');
    assert.equal(await page.locator('#title').textContent(), 'Settings');
    assert.equal(await page.locator('#editor').textContent(), 'General');
    assert.equal(await page.locator('#input').inputValue(), 'Models');
    assert.equal(await page.locator('#input').getAttribute('placeholder'), '搜尋…');
    assert.equal(await page.locator('#select').inputValue(), 'auto');
    assert.equal(await page.locator('#select option').textContent(), '自動');
    assert.equal(await page.locator('#code').textContent(), 'New Conversation');
    await page.waitForFunction(() => window.apiResult);
    assert.deepEqual(await page.evaluate(() => window.apiResult), {value:'auto', title:'Settings'});
    assert(await page.evaluate(() => window.originalStarted));
    await page.evaluate(() => {
      const p = document.createElement('p'); p.id='dynamic';p.textContent='Settings';document.body.append(p);
      document.querySelector('#shadow-host').attachShadow({mode:'open'}).innerHTML='<button>Browser</button>';
    });
    await page.waitForFunction(() => document.getElementById('dynamic').textContent === '設定');
    await page.waitForFunction(() => document.getElementById('shadow-host').shadowRoot.querySelector('button').textContent === '瀏覽器');
    await page.evaluate(() => { window.mutations=0;new MutationObserver(()=>window.mutations++).observe(document.body,{subtree:true,childList:true,attributes:true,characterData:true}); });
    await page.waitForTimeout(400);assert.equal(await page.evaluate(() => window.mutations), 0);assert.deepEqual(errors, []);
    console.log('PASS renderer: emitted native hook, startup/API preservation, dynamic templates, user data exclusion, control values, Shadow DOM, no mutation loop.');
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exit(1); });
