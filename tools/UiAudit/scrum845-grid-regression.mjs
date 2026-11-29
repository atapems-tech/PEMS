import { launchBrowser } from './cdp.mjs';

const { BASE, CHROME } = process.env;
const PORT = Number(process.env.PORT || 9392);
if (!BASE || !CHROME) throw new Error('BASE and CHROME are required');

const browser = await launchBrowser({ chrome: CHROME, port: PORT, locale: 'en', width: 1024, height: 720 });
try {
  // The anonymous sign-in page gives the fixture a same-origin document without touching project data.
  // Load the real component assets and only the inert templates the synthetic grid exercises.
  await browser.goto(BASE + '/Account/Login');
  await browser.ev(`(async () => {
    if (!document.querySelector('link[href*="pems-grid.css"]')) await new Promise((resolve,reject) => {
      const css=document.createElement('link'); css.rel='stylesheet'; css.href='/_content/PEMS.UI/pems-grid.css'; css.onload=resolve; css.onerror=reject; document.head.appendChild(css);
    });
    const holder=document.createElement('div'); holder.innerHTML=${JSON.stringify(`
      <template data-pems-template="dg-root"><div class="pems-grid__shell"><div class="pems-grid__toolbar"><input type="search" class="form-control form-control-sm pems-grid__search" data-slot="search"><div class="pems-grid__tools"><button type="button" data-act="columns" data-slot="columnsBtn"></button><button type="button" data-act="density" data-slot="densityBtn"></button><button type="button" data-act="views" data-slot="viewsBtn"></button><a href="#" data-act="export" data-slot="exportBtn"></a></div></div><div hidden data-slot="bulk"><span data-slot="bulkText"></span><span data-slot="bulkActions"></span><button type="button" data-act="clearSel" data-slot="clearBtn"></button></div><div hidden data-slot="panel"></div><div class="pems-grid__scroller" data-slot="scroller"><div class="pems-grid__head" data-slot="head"></div><div class="pems-grid__filters" data-slot="filters"></div><div class="pems-grid__spacer" data-slot="spacer"><div class="pems-grid__rows" data-slot="rows"></div></div></div><div class="pems-grid__footer"><div data-slot="status"></div><div class="pems-grid__pager" data-slot="pager"><label><span data-slot="pageSizeLabel"></span><select data-slot="pageSize"></select></label><button type="button" data-act="previous" data-slot="previous"></button><span data-slot="page"></span><button type="button" data-act="next" data-slot="next"></button></div></div></div></template>
      <template data-pems-template="dg-hcell"><div class="pems-grid__hcell"><button type="button" data-slot="label"></button><span data-slot="resize"></span></div></template>
      <template data-pems-template="dg-fcell"><div class="pems-grid__fcell"><input type="search" data-slot="input"></div></template>
      <template data-pems-template="dg-row"><div class="pems-grid__row"></div></template>
      <template data-pems-template="dg-cell"><div class="pems-grid__cell" data-slot="text"></div></template>
      <template data-pems-template="dg-cell-actions"><div class="pems-grid__cell"><span class="pems-grid__actions" data-slot="actions"></span></div></template>
      <template data-pems-template="dg-row-link"><a class="btn btn-sm" data-slot="link"></a></template>
      <template data-pems-template="dg-row-button"><button type="button" class="btn btn-sm" data-slot="button"></button></template>
      <template data-pems-template="dg-row-icon"><i data-slot="icon"></i></template>
      <template data-pems-template="dg-row-more"><details class="pems-grid__more"><summary class="pems-grid__icon-btn" data-slot="toggle">...</summary><span class="pems-grid__more-menu" data-slot="menu"></span></details></template>
      <template data-pems-template="dg-page-size-option"><option data-slot="option"></option></template>
    `)}; document.body.appendChild(holder);
    await new Promise((resolve,reject) => { const s=document.createElement('script'); s.src='/_content/PEMS.UI/pems-grid.js'; s.onload=resolve; s.onerror=reject; document.body.appendChild(s); });
  })()`);

  await browser.ev(`(() => {
    const originalFetch = window.fetch.bind(window);
    const rows = Array.from({ length: 41 }, (_, i) => ({ id: i + 1, title: 'Fixture ' + (i + 1) }));
    window.fetch = (url, options) => {
      const text = String(url);
      if (!text.includes('/qa-grid')) return originalFetch(url, options);
      const query = new URL(text, location.origin).searchParams;
      const page = Number(query.get('page') || 1), pageSize = Number(query.get('pageSize') || 20);
      return Promise.resolve({ ok: true, json: () => Promise.resolve({ items: rows.slice((page - 1) * pageSize, page * pageSize), total: rows.length }) });
    };
    const text = (en) => en;
    const config = {
      url:'/qa-grid', idField:'id', pageSize:20, rowHeight:36, height:360, density:'comfortable', selectable:false,
      columns:[
        { key:'title', header:'Title', type:'text', width:220, sortable:true, filterable:true },
        { key:'actions', header:'Actions', type:'actions', width:180, sortable:false, filterable:false, actions:[
          { key:'view', label:'View', url:'#row-{id}', method:'get', tone:'secondary' },
          { key:'edit', label:'Edit', url:'/p/qa-edit?id={id}', method:'get', tone:'secondary' },
          { key:'history', label:'History', url:'/p/qa-history?id={id}', method:'get', tone:'secondary' },
          { key:'download', label:'Download', url:'/p/qa-download?id={id}', method:'get', tone:'secondary' }
        ]}
      ], bulkActions:[], texts:{ search:text('Search'), columns:text('Columns'), density:text('Density'), compact:text('Compact'), comfortable:text('Comfortable'), export:text('Export'), views:text('Views'), saveView:text('Save view'), viewName:text('View name'), loading:text('Loading'), empty:text('No rows'), error:text('Could not load'), rows:text('{0} rows'), selected:text('{0} selected'), selectAllMatching:text('Select all {0}'), clearSelection:text('Clear'), filter:text('Filter'), delete:text('Delete'), more:text('More actions'), viewScopeMe:text('Only me'), previous:text('Previous page'), next:text('Next page'), page:text('Page {0} of {1}'), pageSize:text('Rows per page') }
    };
    document.querySelector('main')?.replaceChildren();
    const root = document.createElement('div'); root.id = 'qa-grid'; root.className = 'pems-grid'; root.setAttribute('data-pems-grid', ''); root.setAttribute('data-config', JSON.stringify(config));
    (document.querySelector('main') || document.body).appendChild(root); window.PemsGrid.init(root);
  })()`);
  await browser.waitFor(`document.querySelector('#qa-grid [data-slot="status"]')?.textContent === '41 rows'`, 5000);

  const initial = await browser.ev(`document.querySelector('#qa-grid [data-slot="page"]')?.textContent`);
  await browser.ev(`document.querySelector('#qa-grid [data-act="next"]').click()`);
  await browser.waitFor(`document.querySelector('#qa-grid [data-slot="page"]')?.textContent === 'Page 2 of 3'`, 3000);
  const page2 = await browser.ev(`({ label:document.querySelector('#qa-grid [data-slot="page"]').textContent, previousDisabled:document.querySelector('#qa-grid [data-act="previous"]').disabled })`);
  await browser.ev(`document.querySelector('#qa-grid [data-act="next"]').click()`);
  await browser.waitFor(`document.querySelector('#qa-grid [data-slot="page"]')?.textContent === 'Page 3 of 3'`, 3000);
  const page3 = await browser.ev(`({ label:document.querySelector('#qa-grid [data-slot="page"]').textContent, nextDisabled:document.querySelector('#qa-grid [data-act="next"]').disabled, hasLastRow:document.querySelector('#qa-grid')?.innerText.includes('Fixture 41') })`);
  await browser.ev(`document.querySelector('#qa-grid [data-act="previous"]').click()`);
  await browser.waitFor(`document.querySelector('#qa-grid [data-slot="page"]')?.textContent === 'Page 2 of 3'`, 3000);

  const urlBefore = await browser.ev('location.href');
  await browser.ev(`(() => { const summary=Array.from(document.querySelectorAll('#qa-grid summary')).find(x => { const r=x.getBoundingClientRect(); return r.top >= 0 && r.bottom <= innerHeight; }); if (!summary) throw new Error('visible action toggle missing'); summary.click(); })()`);
  await browser.waitFor(`document.querySelector('body > .pems-grid__more-menu.is-portal')`, 2000);
  const menu = await browser.ev(`(() => { const el=document.querySelector('body > .pems-grid__more-menu.is-portal'), r=el.getBoundingClientRect(); return { portal:!!el, actions:el?.querySelectorAll('a,button').length, rect:{left:r.left,top:r.top,right:r.right,bottom:r.bottom,width:r.width,height:r.height,viewportWidth:innerWidth,viewportHeight:innerHeight}, inViewport:r.left>=0 && r.top>=0 && r.right<=innerWidth && r.bottom<=innerHeight, url:location.href }; })()`);
  await browser.ev(`(() => { document.body.click(); const cell=Array.from(document.querySelectorAll('#qa-grid .pems-grid__row .pems-grid__cell:not(.pems-grid__cell--actions)')).find(x => { const r=x.getBoundingClientRect(); return r.top >= 0 && r.bottom <= innerHeight; }); if (!cell) throw new Error('visible row body missing'); cell.click(); })()`);
  await browser.waitFor(`location.hash.startsWith('#row-')`, 1000);
  const rowNavigation = await browser.ev('location.hash');
  await browser.ev(`(() => { const s=document.querySelector('#qa-grid [data-slot="pageSize"]'); s.value='50'; s.dispatchEvent(new Event('change',{bubbles:true})); })()`);
  await browser.waitFor(`document.querySelector('#qa-grid [data-slot="page"]')?.textContent === 'Page 1 of 1'`, 3000);
  const resized = await browser.ev(`({ label:document.querySelector('#qa-grid [data-slot="page"]').textContent, previousDisabled:document.querySelector('#qa-grid [data-act="previous"]').disabled, nextDisabled:document.querySelector('#qa-grid [data-act="next"]').disabled })`);
  const events = browser.drain();
  console.log(JSON.stringify({ initial, page2, page3, menu:{ ...menu, urlUnchanged:menu.url === urlBefore }, rowNavigation, resized, events }, null, 2));
} finally {
  await browser.close();
}
