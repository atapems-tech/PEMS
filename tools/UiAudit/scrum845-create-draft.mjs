import { launchBrowser } from './cdp.mjs';

const { BASE, CHROME, PASSWORD, COMPOSE_ROUTE } = process.env;
const PORT = Number(process.env.PORT || 9390);
if (!BASE || !CHROME || !PASSWORD || !COMPOSE_ROUTE) throw new Error('BASE, CHROME, PASSWORD and COMPOSE_ROUTE are required');

const browser = await launchBrowser({ chrome: CHROME, port: PORT, locale: 'en', width: 1366, height: 768 });
await browser.goto(BASE + '/Account/Login');
await browser.ev(`(() => {
  const user = document.querySelector('#UserName, [name="UserName"]');
  const pass = document.querySelector('#Password, #passwordInput, [name="Password"]');
  user.value = 'admin'; pass.value = ${JSON.stringify(PASSWORD)};
  user.dispatchEvent(new Event('input', { bubbles:true })); pass.dispatchEvent(new Event('input', { bubbles:true }));
  document.querySelector('#loginSubmitBtn, button[type="submit"]').click();
})()`);
await browser.settle(1200);
await browser.goto(BASE + COMPOSE_ROUTE);
await browser.ev(`(() => {
  const subject = document.querySelector('[name="subject"], #lcSubject');
  if (!subject) throw new Error('subject missing');
  subject.value = 'SCRUM-845 browser audit draft'; subject.dispatchEvent(new Event('input', { bubbles:true })); subject.dispatchEvent(new Event('change', { bubbles:true }));
  const body = document.querySelector('textarea[name="body"], #composeBody');
  if (body) { body.value = 'Side-by-side browser audit data. No real project information.'; body.dispatchEvent(new Event('input', { bubbles:true })); body.dispatchEvent(new Event('change', { bubbles:true })); }
  const editor = document.querySelector('[contenteditable="true"]');
  if (editor) { editor.innerHTML = '<p>Side-by-side browser audit data. No real project information.</p>'; editor.dispatchEvent(new Event('input', { bubbles:true })); }
  const category = document.querySelector('[name="category"], #lcCategory');
  if (category && !category.value) { const option = Array.from(category.options).find(x => x.value); if (option) { category.value = option.value; category.dispatchEvent(new Event('change', { bubbles:true })); } }
  const save = Array.from(document.querySelectorAll('button, input[type="submit"]')).find(x => /save.*draft/i.test((x.innerText || x.value || '').trim()));
  if (!save) throw new Error('save draft button missing');
  save.click();
})()`);
await browser.waitFor(`(() => location.pathname !== ${JSON.stringify(COMPOSE_ROUTE.split('?')[0])} || /saved|ذخیره/i.test(document.querySelector('#lcSaveText')?.innerText || '') || document.querySelector('.alert-danger, .validation-summary-errors'))()`, 7000);
await browser.settle(500);
const result = await browser.ev(`(() => ({
  url: location.pathname + location.search,
  title: document.title,
  errors: Array.from(document.querySelectorAll('.validation-summary-errors, .field-validation-error, .alert-danger, [data-valmsg-for]')).map(x => (x.innerText||'').trim()).filter(Boolean),
  notices: Array.from(document.querySelectorAll('.alert, .toast, [role="alert"]')).map(x => (x.innerText||'').trim()).filter(Boolean),
  saveState: document.querySelector('#lcSaveText')?.innerText || '',
  subject: document.querySelector('[name="subject"], #lcSubject')?.value || '',
  category: document.querySelector('[name="category"], #lcCategory')?.value || ''
}))()`);
result.events = browser.drain();
console.log(JSON.stringify(result));
await browser.close();
