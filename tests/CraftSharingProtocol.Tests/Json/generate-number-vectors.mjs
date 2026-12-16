// Generates ecmascript-number-vectors.txt: random binary64 values and their
// ECMAScript Number::toString output. Run once with Node: node generate-number-vectors.mjs
import { randomBytes } from "node:crypto";
import { writeFileSync } from "node:fs";

const view = new DataView(new ArrayBuffer(8));
const lines = ["# IEEE 754 binary64 bits (hex) and the ECMAScript String(value), one pair per line."];
while (lines.length <= 2000) {
  const bytes = randomBytes(8);
  for (let i = 0; i < 8; i++) view.setUint8(i, bytes[i]);
  // Half of the values with a narrowed exponent, to cover the plain decimal layouts.
  if (lines.length % 2 === 0) view.setUint16(0, (view.getUint16(0) & 0x800f) | ((0x3e0 + (bytes[0] % 0x70)) << 4));
  const value = view.getFloat64(0);
  if (!Number.isFinite(value)) continue;
  lines.push(view.getBigUint64(0).toString(16).padStart(16, "0") + " " + String(value));
}
writeFileSync(new URL("ecmascript-number-vectors.txt", import.meta.url), lines.join("\n") + "\n");
