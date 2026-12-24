// AR-11 and S05 D6: generic web code reads sports as data. The sport and variant codes come from the reference
// definitions (docs/domain/sports), read the same way as the backend's SportLiteralTests: each file's `variant:` and
// `sport:` lines, plus the variants in README.md's table.
import { readdirSync, readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const codeLine = /^(variant|sport):\s*([A-Z][A-Z0-9_]*)\s*(#.*)?$/;
const tableVariant = /^\|[^|]+\|\s*`([A-Z][A-Z0-9_]*)`/;

/** The repository's docs/domain/sports folder (this package lives in web/packages/config). */
export const sportsFolder = join(dirname(fileURLToPath(import.meta.url)), "..", "..", "..", "docs", "domain", "sports");

/** Every sport and variant code in the reference definitions, sorted. */
export function sportCodes(folder = sportsFolder) {
  const codes = new Set();
  for (const file of readdirSync(folder).filter((name) => name.endsWith(".yaml"))) {
    for (const line of readFileSync(join(folder, file), "utf8").split(/\r?\n/)) {
      const match = codeLine.exec(line);
      if (match) codes.add(match[2]);
    }
  }
  for (const line of readFileSync(join(folder, "README.md"), "utf8").split(/\r?\n/)) {
    const match = tableVariant.exec(line);
    if (match) codes.add(match[1]);
  }
  return [...codes].sort();
}

export const sportLiteralMessage =
  "No sport or variant codes in generic code (AR-11): read sports as data; sport words live in definitions and renderers.";

/**
 * `no-restricted-syntax` selectors for a whole string (or template) literal equal to one of the codes, and for a name
 * that is one: an object key, class field or method, type member (`{ FOOTBALL: … }`, a map by sport), an enum member,
 * or a property read (`renderers.FOOTBALL`), and a code as a word of JSX text (`<p>Plays FOOTBALL</p>`, S09-T6e3; a
 * longer code such as `FOOTBALL_PITCH` is not one). English sport words stay allowed: labels come from definitions.
 * Not caught: a code built from parts, or inside a longer string.
 */
export function sportLiteralSelectors(codes = sportCodes()) {
  if (codes.length === 0) return [];
  const pattern = `/^(${codes.join("|")})$/`;
  return [
    { selector: `Literal[value=${pattern}]`, message: sportLiteralMessage },
    { selector: `TemplateElement[value.raw=${pattern}]`, message: sportLiteralMessage },
    { selector: `Property > Identifier.key[name=${pattern}]`, message: sportLiteralMessage },
    { selector: `PropertyDefinition > Identifier.key[name=${pattern}]`, message: sportLiteralMessage },
    { selector: `MethodDefinition > Identifier.key[name=${pattern}]`, message: sportLiteralMessage },
    { selector: `TSPropertySignature > Identifier.key[name=${pattern}]`, message: sportLiteralMessage },
    { selector: `TSEnumMember > Identifier.id[name=${pattern}]`, message: sportLiteralMessage },
    { selector: `MemberExpression[computed=false] > Identifier.property[name=${pattern}]`, message: sportLiteralMessage },
    { selector: `JSXText[value=/(^|[^A-Za-z0-9_])(${codes.join("|")})([^A-Za-z0-9_]|$)/]`, message: sportLiteralMessage },
  ];
}
