import { chromium } from 'playwright';
import fs from 'node:fs';
const [, , mode, outDir] = process.argv;
const browser = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
const page = await browser.newPage();
page.on('console', (m) => console.log('page:', m.text()));
page.on('pageerror', (e) => console.log('error:', e.message));
await page.goto('http://localhost:8765/index.html');
await page.waitForFunction(() => window.ready === true);
if (mode === 'groups') {
  console.log(JSON.stringify(await page.evaluate(() => window.groupsOf('tooth3'))));
} else {
  fs.mkdirSync(outDir, { recursive: true });
  const jobs = mode === 'sample' ? [['facial', 'base'], ['occlusal', 'base']] : [
    ['facial', 'base'], ['facial', 'crownbase'], ['facial', 'crown'], ['facial', 'M'], ['facial', 'D'], ['facial', 'F'], ['facial', 'O'],
    ['occlusal', 'base'], ['occlusal', 'crown'], ['occlusal', 'M'], ['occlusal', 'D'], ['occlusal', 'F'], ['occlusal', 'L'], ['occlusal', 'O'],
    ['facial', 'implant'],
  ];
  for (const [view, layer] of jobs) {
    const url = await page.evaluate(([v, l]) => window.renderSprite(v, l), [view, layer]);
    fs.writeFileSync(`${outDir}/${view}-${layer}.png`, Buffer.from(url.split(',')[1], 'base64'));
    console.log('wrote', view, layer);
  }
}
await browser.close();
