import { test, expect } from '@playwright/test';
import type { Page } from '@playwright/test';
import { execFileSync } from 'node:child_process';
import { resolve } from 'node:path';
import { randomBytes } from 'node:crypto';

const testPassword = randomBytes(24).toString('base64');

async function register(page: Page, name: string) {
  await page.goto('/');
  await page.getByRole('button', { name: 'Create your player profile' }).click();
  await page.getByLabel('Player name').fill(name);
  await page.getByLabel('Email address').fill(`${name}@example.test`);
  await page.getByLabel('Password', { exact: true }).fill(testPassword);
  await page.getByRole('button', { name: 'Create account', exact: true }).click();
  await expect(page.getByRole('dialog')).toBeHidden();
}

test('two real players complete a synchronized battle, reload and revisit results', async ({ browser }) => {
  const hostContext = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
  const rivalContext = await browser.newContext({ viewport: { width: 1280, height: 900 } });
  const host = await hostContext.newPage();
  const rival = await rivalContext.newPage();
  const suffix = Date.now().toString(36);
  const hostName = `e2e_host_${suffix}`;
  const rivalName = `e2e_rival_${suffix}`;
  try {
    await host.addInitScript(() => {
      const start = OscillatorNode.prototype.start;
      OscillatorNode.prototype.start = function (when?: number) {
        document.documentElement.dataset.audioCues = String(Number(document.documentElement.dataset.audioCues || 0) + 1);
        start.call(this, when);
      };
    });
    await register(host, hostName);
    await register(rival, rivalName);
    await host.getByRole('button', { name: 'Create a room', exact: true }).click();
    await host.getByLabel('Questions', { exact: true }).selectOption('3');
    await host.getByLabel('Time per question').selectOption('15');
    await host.getByRole('button', { name: 'Create room', exact: true }).click();
    const code = await host.locator('.room-code-display strong').innerText();
    await rival.getByRole('button', { name: 'Join a room', exact: true }).click();
    await rival.getByLabel('Room code').fill(code);
    await rival.getByRole('button', { name: 'Join room', exact: true }).click();
    await expect(host.locator('.live-scoreboard')).toContainText(rivalName);
    await expect(rival.getByText('Waiting for the host to start...')).toBeVisible();
    await expect(host.getByText('Live connection', { exact: true })).toBeVisible();
    await expect(rival.getByText('Live connection', { exact: true })).toBeVisible();
    await host.getByRole('button', { name: 'Enable sound', exact: true }).click();
    await expect(host.getByRole('button', { name: 'Mute sound', exact: true })).toHaveAttribute('aria-pressed', 'true');
    await expect.poll(() => host.evaluate(() => Number(document.documentElement.dataset.audioCues))).toBeGreaterThan(0);
    await host.getByRole('button', { name: 'Start battle', exact: true }).click();
    for (let round = 1; round <= 3; round++) {
      await expect(host.getByText(`ROUND ${round} / 3`, { exact: true })).toBeVisible();
      await expect(rival.getByText(`ROUND ${round} / 3`, { exact: true })).toBeVisible();
      await expect(host.locator('.answer-option').first()).toBeEnabled();
      await expect(rival.locator('.question-text')).toHaveText(await host.locator('.question-text').innerText());
      let mutedCues: string | undefined;
      if (round === 1) {
        await host.getByRole('button', { name: 'Get hint', exact: true }).click();
        await rival.getByRole('button', { name: 'Get hint', exact: true }).click();
        await expect(host.locator('.hint-result')).toBeVisible();
        await expect(rival.locator('.hint-result strong')).toHaveText(await host.locator('.hint-result strong').innerText());
        await host.getByRole('button', { name: 'Mute sound', exact: true }).click();
        await expect(host.getByRole('button', { name: 'Enable sound', exact: true })).toHaveAttribute('aria-pressed', 'false');
        mutedCues = await host.evaluate(() => document.documentElement.dataset.audioCues);
      }
      await host.locator('.answer-option:enabled').first().click();
      await rival.locator('.answer-option:enabled').nth(1).click();
      await expect(host.getByText('Answer locked in.', { exact: true })).toBeVisible();
      await expect(host.locator('.answer-option').first()).toBeDisabled();
      await expect(host.getByRole('button', { name: 'Get hint', exact: true })).toBeDisabled();
      if (round === 1) {
        expect(await host.evaluate(() => document.documentElement.dataset.audioCues)).toBe(mutedCues);
        await host.reload();
        await host.getByRole('button', { name: 'My game history', exact: true }).click();
        await host.getByRole('button', { name: 'Rejoin', exact: true }).click();
        await expect(host.getByText('Answer locked in.', { exact: true })).toBeVisible();
      }
    }
    await expect(host.getByText('BATTLE COMPLETE', { exact: true })).toBeVisible();
    await expect(rival.getByText('BATTLE COMPLETE', { exact: true })).toBeVisible();
    await expect(host.locator('.final-score strong')).toHaveText(await rival.locator('.live-scoreboard .scoreboard-row').filter({ hasText: hostName }).locator(':scope > strong').innerText());
    await host.getByRole('button', { name: 'Back to the arena', exact: true }).click();
    await host.getByRole('button', { name: 'My game history', exact: true }).click();
    await expect(host.locator('.history-row')).toContainText(code);
    await host.getByRole('button', { name: 'Results', exact: true }).click();
    await expect(host.getByText('BATTLE COMPLETE', { exact: true })).toBeVisible();
  } finally { await hostContext.close(); await rivalContext.close(); }
});

test('mobile categories, accessible navigation and validation work without horizontal overflow', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto('/');
  await expect(page.locator('.category-card')).toHaveCount(4);
  await page.getByRole('textbox', { name: 'Search categories' }).fill('space');
  await expect(page.locator('.category-card')).toHaveCount(1);
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
  await page.getByRole('button', { name: 'Leaderboard', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Top players' })).toBeVisible();
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await page.getByLabel('Email address').fill('nobody@example.test');
  await page.getByLabel('Password', { exact: true }).fill('wrong-password');
  await page.getByRole('dialog').getByRole('button', { name: 'Sign in', exact: true }).click();
  await expect(page.getByRole('alert')).toContainText('Invalid email or password.');
  await expect(page.getByRole('alert')).toContainText('Request ID:');
});

test('hint rules out one wrong answer and resets for the next question', async ({ page }) => {
  await register(page, `e2e_hint_${Date.now().toString(36)}`);
  await page.getByRole('button', { name: 'Create a room', exact: true }).click();
  await page.getByLabel('Questions', { exact: true }).selectOption('3');
  await page.getByLabel('Time per question').selectOption('20');
  await page.getByRole('button', { name: 'Create room', exact: true }).click();
  await page.getByRole('button', { name: 'Start solo practice', exact: true }).click();
  const response = page.waitForResponse(r => r.url().endsWith('/hint'));
  await page.getByRole('button', { name: 'Get hint', exact: true }).click();
  const hint = await (await response).json();
  expect(hint.text).not.toContain('Rule out option');
  await expect(page.locator('.hint-result strong')).toHaveText(hint.text);
  await expect(page.locator('.answer-option').nth(hint.excludedOption)).toBeDisabled();
  await expect(page.locator('.answer-option.excluded')).toContainText('Ruled out by hint');
  await expect(page.locator('.answer-option:enabled')).toHaveCount(3);
  await page.getByRole('button', { name: 'Get hint', exact: true }).click();
  await expect(page.locator('.hint-result strong')).toHaveText(hint.text);
  await expect(page.locator('.answer-option.excluded')).toHaveCount(1);
  await page.locator('.answer-option:enabled').first().click();
  await expect(page.getByText('Answer locked in.', { exact: true })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Get hint', exact: true })).toBeDisabled();
  await expect(page.locator('.answer-option.correct')).toHaveCount(1);
  const correctAnswer = await page.locator('.answer-option.correct .answer-text').innerText();
  expect(hint.text.toLowerCase()).not.toContain(correctAnswer.toLowerCase());
  await expect(page.locator('.answer-option').nth(hint.excludedOption)).not.toHaveClass(/correct/);
  await expect(page.getByText('ROUND 2 / 3', { exact: true })).toBeVisible();
  await expect(page.locator('.hint-result')).toBeHidden();
  await expect(page.locator('.answer-option.excluded')).toHaveCount(0);
  await expect(page.locator('.answer-option:enabled')).toHaveCount(4);
});

test('hint errors and stalled requests are visible beside the button and allow retry', async ({ page }) => {
  await register(page, `e2e_retry_${Date.now().toString(36)}`);
  await page.getByRole('button', { name: 'Create a room', exact: true }).click();
  await page.getByLabel('Questions', { exact: true }).selectOption('3');
  await page.getByLabel('Time per question').selectOption('20');
  await page.getByRole('button', { name: 'Create room', exact: true }).click();
  await page.getByRole('button', { name: 'Start solo practice', exact: true }).click();
  await page.route('**/hint', route => route.fulfill({
    status: 503, contentType: 'application/problem+json',
    headers: { 'X-Request-Id': 'hint-retry-test' },
    body: JSON.stringify({ detail: 'Hint service unavailable. Try again.' }),
  }));
  await page.getByRole('button', { name: 'Get hint', exact: true }).click();
  await expect(page.locator('.hint-panel [role="alert"]')).toContainText('Hint service unavailable. Try again.');
  await expect(page.locator('.hint-panel [role="alert"]')).toContainText('hint-retry-test');
  await page.unroute('**/hint');
  await page.route('**/hint', () => {});
  await page.getByRole('button', { name: 'Get hint', exact: true }).click();
  await expect(page.locator('.hint-panel [role="status"]')).toContainText('Getting a hint for this question...');
  await expect(page.locator('.hint-panel [role="alert"]')).toContainText('Hint request timed out.');
  await expect(page.locator('.answer-option:enabled')).toHaveCount(4);
  await page.unroute('**/hint');
  await page.getByRole('button', { name: 'Get hint', exact: true }).click();
  await expect(page.locator('.hint-result')).toBeVisible();
  await expect(page.locator('.hint-panel [role="alert"]')).toBeHidden();
  await expect(page.locator('.answer-option:enabled')).toHaveCount(3);
});

test('simulated hint failures are labelled and recover without locking an answer', async ({ page }) => {
  await register(page, `e2e_hints_${Date.now().toString(36)}`);
  await page.getByRole('button', { name: 'Create a room', exact: true }).click();
  await page.getByLabel('Questions', { exact: true }).selectOption('3');
  await page.getByLabel('Time per question').selectOption('20');
  await page.getByRole('button', { name: 'Create room', exact: true }).click();
  await page.getByRole('button', { name: 'Start solo practice', exact: true }).click();
  await expect(page.getByLabel('Hint demonstration')).toBeVisible();
  for (const mode of ['validation', 'timeout']) {
    await page.getByLabel('Hint demonstration').selectOption(mode);
    await page.getByRole('button', { name: 'Get hint', exact: true }).click();
    await expect(page.locator('.hint-result')).toContainText('using a validated local fallback');
    await expect(page.locator('.hint-result')).toContainText('Request ID:');
    await expect(page.locator('.answer-option:enabled')).toHaveCount(3);
  }
  await page.setViewportSize({ width: 390, height: 844 });
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
});

test('administrator can manage categories and questions from the studio', async ({ page }) => {
  test.skip(!process.env.ConnectionStrings__GameVerse, 'Requires local CLI database configuration to promote the test administrator.');
  const suffix = Date.now().toString(36);
  const name = `e2e_admin_${suffix}`;
  const categoryName = `Browser test ${suffix}`;
  await register(page, name);
  execFileSync('dotnet', ['run', '--project', resolve('..', 'backend', 'GameVerse.Api'), '--configuration', process.env.E2E_DOTNET_CONFIGURATION || 'Debug', '--no-build', '--no-launch-profile', '--', '--promote-admin', `${name}@example.test`], { stdio: 'pipe' });
  await page.getByRole('button', { name: 'Sign out' }).click();
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await page.getByLabel('Email address').fill(`${name}@example.test`);
  await page.getByLabel('Password', { exact: true }).fill(testPassword);
  await page.getByRole('dialog').getByRole('button', { name: 'Sign in', exact: true }).click();
  await page.getByRole('button', { name: 'Admin studio', exact: true }).click();
  await page.getByRole('button', { name: 'categories', exact: true }).click();
  await page.getByLabel('Name', { exact: true }).fill(categoryName);
  await page.getByLabel('Description', { exact: true }).fill('Temporary browser test content');
  await page.getByRole('button', { name: 'Save category', exact: true }).click();
  await expect(page.locator('.bank-row')).toContainText([categoryName]);
  await page.getByRole('button', { name: 'questions', exact: true }).click();
  await page.getByLabel('Category', { exact: true }).selectOption({ label: categoryName });
  await page.getByLabel('Question', { exact: true }).fill('Which browser test option is correct?');
  await page.getByLabel('Hint', { exact: true }).fill('Think about the beginning of the alphabet.');
  for (const letter of ['A', 'B', 'C', 'D']) await page.getByLabel(`Option ${letter}`, { exact: true }).fill(`Choice ${letter}`);
  await page.getByRole('button', { name: 'Add question', exact: true }).click();
  const row = page.locator('.bank-row').filter({ hasText: 'Which browser test option is correct?' });
  await expect(row).toBeVisible();
  await row.getByRole('button', { name: /Edit question/ }).click();
  await expect(page.getByLabel('Hint', { exact: true })).toHaveValue('Think about the beginning of the alphabet.');
  await page.getByLabel('Explanation', { exact: true }).fill('Updated by browser automation.');
  await page.getByRole('button', { name: 'Save changes', exact: true }).click();
  await expect(page.getByRole('status')).toContainText('Saved.');
  page.on('dialog', dialog => void dialog.accept());
  await row.getByRole('button', { name: /Delete question/ }).click();
  await expect(row).toBeHidden();
  await page.getByRole('button', { name: 'categories', exact: true }).click();
  await page.getByRole('button', { name: `Delete ${categoryName}`, exact: true }).click();
  await expect(page.getByRole('heading', { name: categoryName, exact: true })).toBeHidden();
  await page.getByRole('button', { name: 'users', exact: true }).click();
  await expect(page.locator('table')).toContainText(name);
});
