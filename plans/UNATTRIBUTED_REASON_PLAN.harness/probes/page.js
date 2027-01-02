// Reads what a report page shows of its scenarios: page.js <TestRunReport.html>
const { chromium } = require('C:/Code/Kronikol4J/playwright/node_modules/playwright-core');
(async () => {
  const browser = await chromium.launch();
  const page = await browser.newPage();
  await page.goto('file:///' + process.argv[2].replace(/\\/g, '/'));
  // The page writes its scenarios after it has loaded, and a busy machine takes longer than any fixed wait: wait for them, open
  // everything, and wait until each one shows its name.
  const when = { polling: 200, timeout: 60000 };
  await page.waitForFunction(() => document.querySelectorAll('details.scenario > summary').length > 0, null, when);
  await page.waitForFunction(() => {
    document.querySelectorAll('details').forEach(d => { d.open = true; });
    return [...document.querySelectorAll('details.scenario > summary')].every(s => s.innerText.trim() !== '');
  }, null, when);
  const found = await page.evaluate(() => {
    const name = summary => summary.innerText.split('\n')[0].replace(/[^\x20-\x7e]/g, '').trim();
    return {
      markers: [...document.querySelectorAll('.no-interactions')].map(m => {
        const s = m.closest('details.scenario');
        return (s ? name(s.querySelector('summary')) : '?') + ' -> ' + m.innerText;
      }),
      diagnostics: [...document.querySelectorAll('.report-diagnostics-list li')].map(l => l.innerText),
      scenarios: [...document.querySelectorAll('details.scenario > summary')].map(name),
    };
  });
  console.log(JSON.stringify(found, null, 1));
  await browser.close();
})();
