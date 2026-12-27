import { buttonVariants } from "@msp/ui/components/button";
import type { Edition } from "@/lib/competitions";

/** The competition's other editions, by a plain form: it works without JavaScript, and with dozens of editions. */
export function EditionSwitcher({ path, editions, chosen }: { path: string; editions: readonly Edition[]; chosen: Edition | null }) {
  return (
    <form action={path} className="flex max-w-full items-end gap-2 tablet:max-w-96 tablet:shrink-0">
      <label className="flex min-w-0 flex-col gap-1 text-sm font-medium">
        Edition
        {/* Keyed: the browser keeps what was chosen when only the default changes. */}
        <select
          key={chosen?.slug}
          name="edition"
          defaultValue={chosen?.slug}
          className="h-11 w-full rounded-md border border-border bg-surface px-3 text-base font-normal focus-visible:outline-2 focus-visible:outline-focus"
        >
          {editions.map((edition) => (
            <option key={edition.id} value={edition.slug}>
              {edition.label}
              {edition.status === "CANCELLED" ? " (cancelled)" : ""}
            </option>
          ))}
        </select>
      </label>
      <button className={buttonVariants({ variant: "outline", className: "border-border" })}>Show</button>
    </form>
  );
}
