/* Looks at every page of the menu, and one record of each list, on a wide screen and on a phone; about a minute and a half for 130 pages.
   Sign in to your own local copy, open any page, paste this file into the console (or run it with the script tool of your browser), then:

       await look()                                        // every page of the menu
       await look({ only: ['/p/work-orders', '/p/mdr'] })  // only these
       await look({ widths: [390] })                       // only the phone

   It only opens pages. It answers the pages with a fault: wider than the screen, a request that failed, a word of the program in the text, a page that
   stays empty. Run it once in English and once in Persian. Nothing in the list = nothing of this kind is broken; how it looks, you still see yourself. */
window.look = async ({ only, widths = [1400, 390], wait = 2300, frames = 4 } = {}) => {
  const menu = [...document.querySelectorAll('nav a[href^="/"], aside a[href^="/"]')].map(a => a.getAttribute('href').split('#')[0]);
  const faults = {}, records = new Set();
  const open = url => new Promise(done => {   // loaded once, then made narrow, as when a phone is turned
    const frame = document.createElement('iframe');
    frame.style.cssText = `position:fixed;inset-inline-start:-3000px;top:0;height:900px;width:${widths[0]}px`;
    frame.src = url;
    let over = false;
    const finish = async () => {
      if (over) return;
      over = true;
      for (const width of widths) {
        frame.style.width = `${width}px`;
        if (width !== widths[0]) await new Promise(next => setTimeout(next, 700));
        try { read(frame.contentWindow, url, width); } catch (e) { (faults[url] ??= []).push(`${width}: did not open (${e.message})`); }
      }
      frame.remove();
      done();
    };
    frame.onload = () => setTimeout(finish, wait);
    setTimeout(finish, 20000);
    document.body.append(frame);
  });
  const read = (w, url, width) => {
    const root = w.document.documentElement, main = w.document.querySelector('main') ?? w.document.body, tell = what => (faults[url] ??= []).push(`${width}: ${what}`);
    const wide = root.scrollWidth - root.clientWidth, failed = w.performance.getEntriesByType('resource').filter(r => r.responseStatus >= 400);
    if (wide > 2) tell(`${wide} pixels wider than the screen`);
    if (width !== widths[0]) return;   // the rest is the same at every width
    for (const r of failed) tell(`${r.responseStatus} ${new URL(r.name).pathname}`);
    const words = main.innerText.match(/undefined|\[object|\{\{[^}]*\}\}|\bNaN\b/g);
    if (words) tell(`in the text: ${[...new Set(words)].join(', ')}`);
    if (main.innerText.trim().length < 20) tell('empty');
    const record = main.querySelector('a[href*="/p/"][href*="id="]')?.getAttribute('href');
    if (record && !only) records.add(record);
  };
  const all = async urls => {
    const left = [...urls];
    await Promise.all(Array.from({ length: frames }, async () => { while (left.length) await open(left.shift()); }));
  };
  const pages = only ?? [...new Set(menu)].filter(url => !/logout|culture|hangfire/i.test(url));
  await all(pages);
  await all([...records].filter(url => !pages.includes(url)));
  return { looked: pages.length + records.size, faults };
};
