#!/usr/bin/env node
// npm dependency licence gate (Spec §3.2 / ADR-0001).
//
// Allowed: MIT, BSD-2-Clause, BSD-3-Clause, Apache-2.0, ISC, CC0-1.0,
// Unlicense, MS-PL, Zlib, PostgreSQL. GPL/AGPL/LGPL and unknown licences fail
// the build. The script reads package-lock.json and falls back to the installed
// package.json when the lock omits the licence field.

import { readFileSync, existsSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const root = resolve(dirname(fileURLToPath(import.meta.url)), "..");
const lockPath = join(root, "package-lock.json");

const ALLOWED = new Set([
  "MIT",
  "ISC",
  "BSD-2-Clause",
  "BSD-3-Clause",
  "Apache-2.0",
  "CC0-1.0",
  "Unlicense",
  "MS-PL",
  "Zlib",
  "PostgreSQL",
]);

// Reviewed exceptions would go here with a link to the ADR. Empty by default.
const OVERRIDES = new Map();

if (!existsSync(lockPath)) {
  console.error("package-lock.json is missing; run `npm install` first.");
  process.exit(2);
}

const lock = JSON.parse(readFileSync(lockPath, "utf8"));
const packages = lock.packages ?? {};
const issues = [];
const counts = new Map();

for (const [path, meta] of Object.entries(packages)) {
  if (!path || path === "" || meta.link) {
    continue;
  }
  const name = meta.name ?? path.replace(/^.*node_modules\//, "");
  let license = normalize(meta.license);
  let resolvedFrom = "package-lock.json";

  if (!license) {
    const manifestPath = join(root, path, "package.json");
    if (existsSync(manifestPath)) {
      const manifest = JSON.parse(readFileSync(manifestPath, "utf8"));
      license = normalize(manifest.license);
      resolvedFrom = "package.json";
    }
  }

  if (!license) {
    issues.push(`${name}: missing licence (${resolvedFrom})`);
    continue;
  }

  const override = OVERRIDES.get(name);
  const effective = override ?? license;
  counts.set(effective, (counts.get(effective) ?? 0) + 1);

  if (!isAllowed(effective)) {
    issues.push(`${name}: disallowed licence ${effective}`);
  }
}

const summary = [...counts.entries()]
  .sort((a, b) => b[1] - a[1])
  .map(([license, count]) => `${license} × ${count}`)
  .join(", ");

console.log(`npm licence scan: ${summary || "no packages"}`);

if (issues.length > 0) {
  console.error("\nLicence gate failed:");
  for (const issue of issues) {
    console.error(`  - ${issue}`);
  }
  console.error("\nUpdate the allowlist in docs/adr/0001-license-and-dependency-allowlist.md first.");
  process.exit(1);
}

console.log("Licence gate passed.");

function normalize(value) {
  if (!value) {
    return "";
  }
  if (typeof value === "string") {
    return value.trim();
  }
  if (typeof value === "object" && typeof value.type === "string") {
    return value.type.trim();
  }
  return "";
}

function isAllowed(expression) {
  if (ALLOWED.has(expression)) {
    return true;
  }
  // SPDX expression: every disjunct must be fully allowed (OR = choice).
  return expression.split(/\s+OR\s+/i).some((branch) => {
    const terms = branch.split(/\s+AND\s+/i).map((term) => term.replace(/[()]/g, "").trim());
    return terms.length > 0 && terms.every((term) => ALLOWED.has(term));
  });
}
