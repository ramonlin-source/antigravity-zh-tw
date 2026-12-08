(() => {
  if (window.top !== window || location.protocol !== 'https:' || location.hostname !== '127.0.0.1') return;
  if (window.__agzhUpdaterActive) return;
  window.__agzhUpdaterActive = true;
  const translations = new Map(__AGZH_TRANSLATIONS__);
  const normalize = s => s.replace(/\s+/g, ' ').trim();
  const fixed = new Map(), patterns = [];
  const escape = s => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  for (const [en, zh] of translations) {
    if (typeof en !== 'string' || typeof zh !== 'string' || en === zh || normalize(en).length < 2) continue;
    if (!/{{\d+}}/.test(en)) { fixed.set(normalize(en), zh.trim()); continue; }
    const parts = en.trim().split(/({{\d+}})/g), indices = [];
    const literals = parts.filter(p => !/^{{\d+}}$/.test(p));
    if ((literals.join('').match(/[a-zA-Z]/g) || []).length < 2) continue;
    for (const p of parts) { const m = /^{{(\d+)}}$/.exec(p); if (m) indices.push(Number(m[1])); }
    const anchor = literals.filter(p => /[a-zA-Z]/.test(p)).sort((a,b) => b.length-a.length)[0]?.trim() || '';
    const expression = escape(en.trim()).replace(/\\\{\\\{\d+\\\}\\\}/g, '([\\s\\S]*?)').replace(/ /g, '\\s+');
    patterns.push({regex:new RegExp('^'+expression+'$'),indices,anchor,zh:zh.trim(),weight:literals.join('').length});
  }
  patterns.sort((a,b) => b.weight-a.weight);
  function translate(value) {
    const text = normalize(value);
    if (!/[a-zA-Z]/.test(text) || text.length > 4000) return value;
    let result = fixed.get(text);
    if (result === undefined) {
      for (const p of patterns) {
        if (p.anchor && !text.includes(p.anchor)) continue;
        const m = p.regex.exec(text); if (!m) continue;
        const values = new Map(p.indices.map((i,n) => [i,m[n+1]]));
        result = p.zh.replace(/{{(\d+)}}/g, (_,i) => values.get(Number(i)) ?? ''); break;
      }
    }
    if (result === undefined) return value;
    const spaces = value.match(/^(\s*)[\s\S]*?(\s*)$/);
    return spaces[1]+result+spaces[2];
  }
  const privateSelector = [
    'script','style','noscript','pre','code','svg','math','.xterm',
    '[contenteditable]:not([contenteditable="false"])','[data-lexical-editor]',
    '[role="textbox"]','[role="log"]','[role="feed"]',
    ...['user-message-content','user-message-bubble','agent-message-bubble','teammate-message-bubble',
      'live-user-turn','pending-user-messages','commentable-content','feed-details-plan-content',
      'automation-instructions-markdown','vcs-commit-message','sidecar-logs-content','conversation-list-sidebar',
      'file-title-name','doc-row-title','coordinator-card-title','coordinator-hover-card-title','sidebar-agent-hover-card-title',
      'session-ref-title','hover-card-title','side-question-tab-header-title','subagent-tab-header-title','running-group-title'
    ].map(id => '[data-testid="'+id+'"]'), '#agzh-updater-status'
  ].join(',');
  const parent = el => el.parentElement || el.getRootNode()?.host || null;
  function protectedNode(el) { for (;el;el=parent(el)) if (el.matches(privateSelector)) return true; return false; }
  const observed = new WeakSet(); let pending = false, stopped = false;
  const observer = new MutationObserver(records => {
    if (records.some(r => !protectedNode(r.target.nodeType === 1 ? r.target : r.target.parentElement))) schedule();
  });
  function observe(root) {
    if (observed.has(root)) return; observed.add(root);
    observer.observe(root,{subtree:true,childList:true,characterData:true,attributes:true,attributeFilter:['title','aria-label','placeholder','alt']});
  }
  function scan(root) {
    if (root.nodeType === 1) {
      if (protectedNode(root)) return;
      for (const attr of ['title','aria-label','placeholder','alt']) {
        const value = root.getAttribute(attr); if (!value) continue;
        const next = translate(value); if (next !== value) root.setAttribute(attr,next);
      }
      if (root.matches('input,textarea,option:not([value])')) return;
      if (root.shadowRoot) { observe(root.shadowRoot); scan(root.shadowRoot); }
    }
    for (const node of root.childNodes) {
      if (node.nodeType === 3) { const next = translate(node.nodeValue); if (next !== node.nodeValue) node.nodeValue = next; }
      else if (node.nodeType === 1) scan(node);
    }
  }
  function run() { pending = false; if (!stopped && document.body) { try { scan(document.body); } catch {} } }
  function schedule() { if (!pending && !stopped) { pending = true; setTimeout(run,100); } }
  function start() {
    observe(document.body); run(); document.documentElement.lang = 'zh-TW';
    const el = document.createElement('div'); el.id = 'agzh-updater-status';
    el.textContent = '繁體中文介面已載入';
    el.style.cssText = 'position:fixed;bottom:8px;right:8px;z-index:2147483647;background:#164e36;color:white;padding:8px 12px;border-radius:6px;font:13px sans-serif;pointer-events:none';
    document.body.append(el); setTimeout(() => el.remove(),8000);
  }
  window.addEventListener('pagehide', () => { stopped = true; observer.disconnect(); }, {once:true});
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded',start,{once:true}); else start();
})();
