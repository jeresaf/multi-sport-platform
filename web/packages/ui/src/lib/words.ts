// Codes in the words both apps use (S10 D23): a code from a definition or a structure, a pairing by its round, and the
// side a pairing's winner or loser takes.

/** A code as people read it: "TENANT_OWNER" → "Tenant owner". */
export function humanizeCode(code: string): string {
  const words = code.toLowerCase().split("_").filter(Boolean).join(" ");
  return words.charAt(0).toUpperCase() + words.slice(1);
}

/** A pairing's code in words: its round, then its place in the round (`ROUND_3_2` → "Round 3, pairing 2"). */
export function pairingWords(code: string): string {
  const match = /^(.*)_(\d+)$/.exec(code);
  return match ? `${humanizeCode(match[1]!)}, pairing ${match[2]}` : humanizeCode(code);
}

/** Who takes a side not decided yet ("Winner of Semi finals, pairing 1"), or null for any other kind of side. */
export function slotWords(kind: string, pairingCode: string | null): string | null {
  if (pairingCode === null) return null;
  if (kind === "WINNER_OF") return `Winner of ${pairingWords(pairingCode)}`;
  if (kind === "LOSER_OF") return `Loser of ${pairingWords(pairingCode)}`;
  return null;
}
