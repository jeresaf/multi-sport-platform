"use client";

// One parameter of a format or a ruleset template, to change (S09 D21: the wizard's Format and Rules steps): a whole
// number, yes or no, one of a list, a day, or an ordered list of values each once. The label, the help and what may be
// chosen come from the definition (AR-29); values are labelled by the caller (a template's tiebreakers from its
// catalogue). A nullable value left empty is null, said by `unsetLabel` ("No limit"); the resolver checks the rest.
import { Button } from "@msp/ui/components/button";
import { Checkbox } from "@msp/ui/components/checkbox";
import { Label } from "@msp/ui/components/label";
import { ArrowDown, ArrowUp, Plus, X } from "lucide-react";
import { useState } from "react";
import { FormField } from "@/components/form-field";
import { SelectField } from "@/components/select-field";
import { numberRange, type Parameter, type ParameterValue } from "@/lib/parameters";
import { codeLabel } from "@/lib/sport-definition";

const isNullable = (parameter: Parameter) => "nullable" in parameter && parameter.nullable;

export function ParameterInput({
  id,
  parameter,
  value,
  onChange,
  error,
  valueLabel = codeLabel,
  unsetLabel,
}: Readonly<{
  id: string;
  parameter: Parameter;
  value: ParameterValue;
  onChange: (value: ParameterValue) => void;
  error?: string;
  /** A choice's or a list's value in words. */
  valueLabel?: (code: string) => string;
  /** What an empty nullable value means ("No limit"). */
  unsetLabel?: string;
}>) {
  const nullable = isNullable(parameter);
  const empty = nullable ? `Leave empty: ${unsetLabel ?? "not set"}.` : null;
  const hint = (allowed: string | null) =>
    [parameter.description, allowed, empty].filter(Boolean).join(" ") || undefined;

  switch (parameter.type) {
    case "NUMBER":
      return (
        <FormField
          id={id}
          label={parameter.label}
          type="number"
          inputMode="numeric"
          step={1}
          min={parameter.min ?? undefined}
          max={parameter.max ?? undefined}
          hint={hint(`${numberRange(parameter.min, parameter.max)}.`)}
          // Kept as typed and refused here: cutting 1.5 down to 1 would save a value nobody chose.
          error={typeof value === "number" && !Number.isInteger(value) ? "Give a whole number." : error}
          value={typeof value === "number" ? String(value) : ""}
          onChange={(event) => {
            const typed = event.target.value.trim();
            const number = Number(typed);
            onChange(typed === "" || !Number.isFinite(number) ? null : number);
          }}
        />
      );
    case "DATE":
      return (
        <FormField
          id={id}
          label={parameter.label}
          type="date"
          hint={hint(null)}
          error={error}
          value={typeof value === "string" ? value : ""}
          onChange={(event) => onChange(event.target.value || null)}
        />
      );
    case "CHOICE":
      return (
        <SelectField
          id={id}
          label={parameter.label}
          hint={hint(null)}
          error={error}
          value={typeof value === "string" ? value : ""}
          onChange={(event) => onChange(event.target.value || null)}
        >
          {nullable || typeof value !== "string" ? <option value="">{unsetLabel ?? "Not set"}</option> : null}
          {parameter.values.map((code) => (
            <option key={code} value={code}>
              {valueLabel(code)}
            </option>
          ))}
        </SelectField>
      );
    case "FLAG":
      return (
        <FlagInput id={id} parameter={parameter} value={value === true} onChange={onChange} hint={hint(null)} error={error} />
      );
    case "LIST":
      return (
        <ListInput
          id={id}
          parameter={parameter}
          value={Array.isArray(value) ? value : []}
          onChange={onChange}
          hint={hint(null)}
          error={error}
          valueLabel={valueLabel}
        />
      );
  }
}

function Messages({ id, hint, error }: Readonly<{ id: string; hint?: string; error?: string }>) {
  return (
    <>
      {hint ? (
        <p id={`${id}-hint`} className="text-sm text-muted-foreground">
          {hint}
        </p>
      ) : null}
      {error ? (
        <p id={`${id}-error`} className="text-sm text-destructive">
          {error}
        </p>
      ) : null}
    </>
  );
}

const describedBy = (id: string, hint?: string, error?: string) =>
  [hint ? `${id}-hint` : null, error ? `${id}-error` : null].filter(Boolean).join(" ") || undefined;

function FlagInput({
  id,
  parameter,
  value,
  onChange,
  hint,
  error,
}: Readonly<{
  id: string;
  parameter: Parameter;
  value: boolean;
  onChange: (value: ParameterValue) => void;
  hint?: string;
  error?: string;
}>) {
  return (
    <div className="grid gap-2">
      <div className="flex min-h-11 items-center gap-3">
        <Checkbox
          id={id}
          checked={value}
          aria-invalid={error ? true : undefined}
          aria-describedby={describedBy(id, hint, error)}
          onCheckedChange={(checked) => onChange(checked === true)}
        />
        <Label htmlFor={id}>{parameter.label}</Label>
      </div>
      <Messages id={id} hint={hint} error={error} />
    </div>
  );
}

/**
 * An ordered list of the parameter's values, each once: moved up or down, removed, and added back from those left
 * out. Every control names its value, so a screen reader hears which one it moves.
 */
function ListInput({
  id,
  parameter,
  value,
  onChange,
  hint,
  error,
  valueLabel,
}: Readonly<{
  id: string;
  parameter: Parameter;
  value: readonly string[];
  onChange: (value: ParameterValue) => void;
  hint?: string;
  error?: string;
  valueLabel: (code: string) => string;
}>) {
  const left = parameter.values.filter((code) => !value.includes(code));
  const [adding, setAdding] = useState("");
  const toAdd = left.includes(adding) ? adding : (left[0] ?? "");
  const move = (index: number, by: number) => {
    const next = [...value];
    [next[index], next[index + by]] = [next[index + by]!, next[index]!];
    onChange(next);
  };

  return (
    <fieldset
      className="grid gap-2"
      aria-describedby={describedBy(id, hint, error)}
      aria-invalid={error ? true : undefined}
    >
      <legend className="mb-1 text-sm font-medium">{parameter.label}</legend>
      <Messages id={id} hint={hint} />
      {value.length === 0 ? (
        <p className="text-sm text-muted-foreground">None chosen.</p>
      ) : (
        <ol aria-label={`${parameter.label} in order`} className="grid gap-1">
          {value.map((code, index) => (
            <li key={code} className="flex flex-wrap items-center gap-1">
              <span className="min-w-0 flex-1 break-words">
                {index + 1}. {valueLabel(code)}
              </span>
              <Button
                type="button"
                variant="ghost"
                size="icon"
                aria-label={`Move ${valueLabel(code)} up`}
                disabled={index === 0}
                onClick={() => move(index, -1)}
              >
                <ArrowUp aria-hidden="true" />
              </Button>
              <Button
                type="button"
                variant="ghost"
                size="icon"
                aria-label={`Move ${valueLabel(code)} down`}
                disabled={index === value.length - 1}
                onClick={() => move(index, 1)}
              >
                <ArrowDown aria-hidden="true" />
              </Button>
              <Button
                type="button"
                variant="ghost"
                size="icon"
                aria-label={`Remove ${valueLabel(code)}`}
                onClick={() => onChange(value.filter((item) => item !== code))}
              >
                <X aria-hidden="true" />
              </Button>
            </li>
          ))}
        </ol>
      )}
      {left.length > 0 ? (
        <div className="flex flex-wrap items-end gap-2">
          <div className="min-w-0 flex-1">
            <SelectField
              id={`${id}-add`}
              label={`Add to ${parameter.label.toLowerCase()}`}
              value={toAdd}
              onChange={(event) => setAdding(event.target.value)}
            >
              {left.map((code) => (
                <option key={code} value={code}>
                  {valueLabel(code)}
                </option>
              ))}
            </SelectField>
          </div>
          <Button type="button" variant="outline" onClick={() => onChange([...value, toAdd])}>
            <Plus aria-hidden="true" />
            Add to the end
          </Button>
        </div>
      ) : null}
      <Messages id={id} error={error} />
    </fieldset>
  );
}
