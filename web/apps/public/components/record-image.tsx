/** A competition's logo or a team's badge beside its name, or the name's first letter without one. */
export function RecordImage({ name, url, size }: { name: string; url: string | null; size: "small" | "large" }) {
  const box = size === "small" ? "size-10" : "size-16 tablet:size-20";
  const pixels = size === "small" ? 40 : 80;
  return url === null ? (
    <span
      aria-hidden="true"
      className={`flex shrink-0 items-center justify-center rounded-full bg-surface-muted font-medium text-text-muted ${box}`}
    >
      {name.charAt(0)}
    </span>
  ) : (
    // The API's own small WebP on the site's address: next/image would only resize it again.
    // eslint-disable-next-line @next/next/no-img-element
    <img src={url} alt="" width={pixels} height={pixels} className={`shrink-0 object-contain ${box}`} />
  );
}
