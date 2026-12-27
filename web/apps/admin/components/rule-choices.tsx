import type { UseFormRegisterReturn } from "react-hook-form";

export type RuleChoice<T extends string> = Readonly<{ value: T; label: string; detail: string }>;

/** One of the organisation's rules (Settings) as choices, each explained. */
export function RuleChoices<T extends string>({
  name,
  legend,
  choices,
  registration,
}: Readonly<{ name: string; legend: string; choices: ReadonlyArray<RuleChoice<T>>; registration: UseFormRegisterReturn }>) {
  return (
    <fieldset className="grid gap-3">
      <legend className="mb-1 font-semibold">{legend}</legend>
      {choices.map((choice) => {
        const id = `${name}-${choice.value}`;
        return (
          <div key={choice.value} className="flex min-h-11 items-start gap-3">
            <input
              id={id}
              type="radio"
              value={choice.value}
              aria-describedby={`${id}-detail`}
              className="mt-1 size-5 shrink-0 accent-primary"
              {...registration}
            />
            <span className="grid gap-0.5">
              <label htmlFor={id} className="font-medium">
                {choice.label}
              </label>
              <span id={`${id}-detail`} className="text-sm text-muted-foreground">
                {choice.detail}
              </span>
            </span>
          </div>
        );
      })}
    </fieldset>
  );
}
