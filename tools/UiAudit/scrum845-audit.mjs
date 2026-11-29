import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { launchBrowser } from './cdp.mjs';

const BASE = process.env.BASE;
const CHROME = process.env.CHROME;
const OUT = process.env.OUT;
const VARIANT = process.env.VARIANT;
const ROUTES = JSON.parse(process.env.ROUTES);
const USER = process.env.USER_NAME || 'admin';
const OLD_PASSWORD = process.env.OLD_PASSWORD;
const PASSWORD = process.env.PASSWORD;
const PORT = Number(process.env.PORT || 9380);

if (!BASE || !CHROME || !OUT || !VARIANT || !OLD_PASSWORD || !PASSWORD)
  throw new Error('BASE, CHROME, OUT, VARIANT, OLD_PASSWORD and PASSWORD are required');

mkdirSync(OUT, { recursive: true });

const browser = await launchBrowser({ chrome: CHROME, port: PORT, locale: 'en', width: 1366, height: 768 });

async function login(password) {
  await browser.goto(BASE + '/Account/Login');
  await browser.ev(`(() => {
    const user = document.querySelector('#UserName, [name="UserName"]');
    const pass = document.querySelector('#Password, #passwordInput, [name="Password"]');
    const submit = document.querySelector('#loginSubmitBtn, button[type="submit"]');
    if (!user || !pass || !submit) throw new Error('login controls missing');
    user.value = ${JSON.stringify(USER)};
    pass.value = ${JSON.stringify(password)};
    user.dispatchEvent(new Event('input', { bubbles: true }));
    pass.dispatchEvent(new Event('input', { bubbles: true }));
    submit.click();
  })()`);
  await browser.settle(1200);
  return new URL(await browser.ev('location.href'));
}

async function completePasswordChange() {
  const fields = await browser.ev(`Array.from(document.querySelectorAll('input[type="password"]')).map(x => ({ id:x.id, name:x.name }))`);
  if (fields.length < 2) throw new Error(`password-change fields missing: ${JSON.stringify(fields)}`);
  await browser.ev(`(() => {
    const inputs = Array.from(document.querySelectorAll('input[type="password"]'));
    const oldPassword = ${JSON.stringify(OLD_PASSWORD)};
    const newPassword = ${JSON.stringify(PASSWORD)};
    for (let i = 0; i < inputs.length; i++) {
      const key = (inputs[i].name + ' ' + inputs[i].id).toLowerCase();
      inputs[i].value = key.includes('current') || key.includes('old') ? oldPassword : newPassword;
      inputs[i].dispatchEvent(new Event('input', { bubbles: true }));
    }
    const submit = document.querySelector('button[type="submit"], input[type="submit"]');
    if (!submit) throw new Error('password-change submit missing');
    submit.click();
  })()`);
  await browser.settle(1500);
}

let landed = await login(OLD_PASSWORD);
if (landed.pathname.toLowerCase().includes('changepassword')) {
  await completePasswordChange();
  landed = new URL(await browser.ev('location.href'));
}
if (landed.pathname.startsWith('/Account/')) landed = await login(PASSWORD);
if (landed.pathname.startsWith('/Account/')) throw new Error(`login failed at ${landed.pathname}`);

const report = { base: BASE, variant: VARIANT, createdAt: new Date().toISOString(), pages: [] };
let detailsRoute = ROUTES.details;

for (const locale of ['en', 'fa']) {
  await browser.setCookie('.AspNetCore.Culture', locale === 'fa' ? 'c%3Dfa%7Cuic%3Dfa' : 'c%3Den%7Cuic%3Den', BASE);
  for (const viewport of [{ name: 'desktop', width: 1366, height: 768 }, { name: 'mobile', width: 375, height: 800 }]) {
    await browser.setViewport(viewport.width, viewport.height);
    for (const [screen, configuredRoute] of Object.entries(ROUTES)) {
      const route = screen === 'details' ? detailsRoute : configuredRoute;
      if (!route || route === 'auto') continue;
      browser.drain();
      const finalUrl = await browser.goto(BASE + route);
      const meta = await browser.ev(`(() => ({
        title: document.title,
        lang: document.documentElement.lang,
        dir: document.documentElement.dir,
        h1: Array.from(document.querySelectorAll('h1')).map(x => x.innerText.trim()).filter(Boolean),
        buttons: Array.from(document.querySelectorAll('button, [role="button"], .btn')).map(x => ({ text:(x.innerText||'').trim(), title:x.title||'', aria:x.getAttribute('aria-label')||'' })).filter(x => x.text || x.title || x.aria),
        links: Array.from(document.querySelectorAll('a[href]')).map(x => ({ text:(x.innerText||'').trim(), href:x.getAttribute('href'), title:x.title||'' })).filter(x => x.text || x.title).slice(0, 120),
        columns: Array.from(document.querySelectorAll('table thead th')).map(x => (x.innerText||x.title||'').trim()),
        fields: Array.from(document.querySelectorAll('input, select, textarea')).map(x => ({ name:x.name||x.id, type:x.type||x.tagName.toLowerCase(), placeholder:x.placeholder||'' })).slice(0, 120),
        empty: Array.from(document.querySelectorAll('.empty-state, [data-empty], .alert')).map(x => (x.innerText||'').trim()).filter(Boolean),
        bodyWidth: document.body.scrollWidth,
        viewportWidth: innerWidth
      }))()`);
      const events = browser.drain();
      report.pages.push({ locale, viewport: viewport.name, screen, requestedRoute: route, finalPath: finalUrl.pathname + finalUrl.search, ...meta, events });

      if (screen === 'letters' && (!detailsRoute || detailsRoute === 'auto')) {
        detailsRoute = await browser.ev(`(() => {
          const links = Array.from(document.querySelectorAll('a[href]'));
          return links.map(x => x.getAttribute('href')).find(h => h && (h.toLowerCase().includes('/letter/details/') || h.toLowerCase().includes('/p/letter-details?id='))) || 'auto';
        })()`);
      }

      const primary = locale === 'en' && viewport.name === 'desktop';
      const suffix = primary ? '' : `-${locale}-${viewport.name}`;
      const file = primary
        ? `${screen}-${VARIANT === 'old' ? 'old' : 'new-before'}.jpg`
        : `${screen}-${VARIANT}${suffix}.jpg`;
      const shot = await browser.send('Page.captureScreenshot', { format: 'jpeg', quality: 85, captureBeyondViewport: false });
      writeFileSync(join(OUT, file), Buffer.from(shot.result.data, 'base64'));
    }
  }
}

writeFileSync(join(OUT, `report-${VARIANT}.json`), JSON.stringify(report, null, 2));
await browser.close();
console.log(JSON.stringify({ variant: VARIANT, pages: report.pages.length, detailsRoute, out: OUT }));
