import { expect, test, type Page } from "@playwright/test";

// The DEMO tenants (backend seeder `tenancy.demo.tenants`), visited by their platform subdomains.
const tenants = [
  { slug: "kmsa", name: "Kampala Metro Sports Association" },
  { slug: "elssc", name: "Eastern Lakes Schools Sports Council" },
] as const;

const siteUrl = (host: string) => `http://${host}.localhost:3000/`;

async function expectTenantHome(page: Page, name: string) {
  await expect(page).toHaveTitle(name);
  await expect(page.getByRole("banner").getByRole("link", { name })).toHaveAttribute("href", "/");
  await expect(page.getByRole("heading", { level: 1, name: /^Today, / })).toBeVisible();
  await expect(page.getByRole("contentinfo")).toHaveText(`${name} · Runs on MSP`);
}

for (const tenant of tenants) {
  test(`${tenant.slug}.localhost shows ${tenant.name}`, async ({ page }) => {
    const response = await page.goto(siteUrl(tenant.slug));

    expect(response?.status()).toBe(200);
    await expectTenantHome(page, tenant.name);
  });
}

for (const path of ["", "no/such-page"]) {
  test(`an unknown host shows the not-found page at /${path}`, async ({ page }) => {
    const response = await page.goto(`${siteUrl("no-such-site")}${path}`);

    expect(response?.status()).toBe(404);
    await expect(page).toHaveTitle("Page not found");
    await expect(page.getByRole("heading", { level: 1, name: "We can't find this page" })).toBeVisible();
    await expect(page.getByRole("banner")).toHaveCount(0);
    await expect(page.getByText("Kampala Metro Sports Association")).toHaveCount(0);
  });
}

test.describe("without JavaScript", () => {
  test.use({ javaScriptEnabled: false });

  test("an unknown page of a site says so inside the site, with a way back", async ({ page }) => {
    const response = await page.goto(`${siteUrl("kmsa")}no/such-page`);

    expect(response?.status()).toBe(404);
    await expect(page).toHaveTitle("Page not found · Kampala Metro Sports Association");
    await expect(page.getByRole("banner").getByRole("link", { name: "Kampala Metro Sports Association" })).toBeVisible();
    await expect(page.getByRole("heading", { level: 1, name: "We can't find this page" })).toBeVisible();
    await expect(page.getByRole("contentinfo")).toHaveText("Kampala Metro Sports Association · Runs on MSP");
    await page.getByRole("link", { name: "Go to the home page" }).click();
    await expectTenantHome(page, "Kampala Metro Sports Association");
  });
});

// Screenshots for the PR (web.md: phone, tablet, desktop; light and dark). CI uploads e2e/screenshots as an artifact.
const widths = [
  { name: "phone", width: 375, height: 812 },
  { name: "tablet", width: 820, height: 1180 },
  { name: "desktop", width: 1280, height: 800 },
] as const;

for (const size of widths) {
  test(`screenshots at ${size.name} width`, async ({ page }) => {
    await page.setViewportSize({ width: size.width, height: size.height });

    for (const colorScheme of ["light", "dark"] as const) {
      await page.emulateMedia({ colorScheme });
      const suffix = `${size.name}-${colorScheme}`;

      for (const tenant of tenants) {
        await page.goto(siteUrl(tenant.slug));
        await expectTenantHome(page, tenant.name);
        await page.screenshot({ path: `screenshots/${tenant.slug}-${suffix}.png`, fullPage: true });
      }

      for (const [name, url] of [
        ["not-found", siteUrl("no-such-site")],
        ["site-not-found", `${siteUrl("kmsa")}no/such-page`],
      ] as const) {
        await page.goto(url);
        await expect(page.getByRole("heading", { level: 1, name: "We can't find this page" })).toBeVisible();
        await page.screenshot({ path: `screenshots/${name}-${suffix}.png`, fullPage: true });
      }
    }
  });
}
