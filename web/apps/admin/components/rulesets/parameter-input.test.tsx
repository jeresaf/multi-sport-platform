// A parameter to change (S09 T6b1): each type's input with the definition's label, help and range; a nullable value
// left empty is null and says what that means; an ordered list moves, removes and adds its values, each once.
import { cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import { useState } from "react";
import { afterEach, describe, expect, it } from "vitest";
import type { Parameter, ParameterValue } from "@/lib/parameters";
import { ringLeague } from "@/test/ruleset-templates";
import { ParameterInput } from "./parameter-input";

afterEach(cleanup);

const changes: ParameterValue[] = [];

function Shown({ parameter, initial, unsetLabel }: Readonly<{ parameter: Parameter; initial: ParameterValue; unsetLabel?: string }>) {
  const [value, setValue] = useState(initial);
  return (
    <ParameterInput
      id="parameter"
      parameter={parameter}
      value={value}
      onChange={(next) => {
        changes.push(next);
        setValue(next);
      }}
      valueLabel={(code) => ringLeague.tiebreakers.find((item) => item.code === code)?.label ?? code}
      unsetLabel={unsetLabel}
    />
  );
}

const youngest: Parameter = {
  type: "NUMBER",
  label: "Youngest age",
  description: "In whole years on the age reference day.",
  min: 5,
  max: 99,
  values: [],
  nullable: true,
  default: null,
};

describe("parameter input", () => {
  it("takes a whole number within its range, and empty as null for a nullable one", () => {
    changes.length = 0;
    render(<Shown parameter={youngest} initial={null} unsetLabel="No limit" />);
    const input = screen.getByLabelText("Youngest age") as HTMLInputElement;
    expect(input.value).toBe("");
    expect(input.min).toBe("5");
    expect(input.max).toBe("99");
    expect(screen.getByText("In whole years on the age reference day. 5 to 99. Leave empty: No limit.")).toBeTruthy();

    fireEvent.change(input, { target: { value: "16" } });
    fireEvent.change(input, { target: { value: "" } });
    expect(changes).toEqual([16, null]);
  });

  it("offers a choice's values in words, a flag as a checkbox and a day as a date", () => {
    changes.length = 0;
    const coverage = ringLeague.parameters["contest.coverage_default"]!;
    render(<Shown parameter={coverage} initial="DETAILED" />);
    const select = screen.getByLabelText("Coverage of a bout") as HTMLSelectElement;
    expect([...select.options].map((option) => option.value)).toEqual(["STANDARD", "DETAILED"]);
    fireEvent.change(select, { target: { value: "STANDARD" } });
    cleanup();

    render(<Shown parameter={ringLeague.parameters["standings.h2h_reapply"]!} initial={false} />);
    fireEvent.click(screen.getByRole("checkbox", { name: "Head-to-head again among crews still level" }));
    cleanup();

    const day: Parameter = { ...youngest, type: "DATE", label: "Age reference day", description: null, min: null, max: null };
    render(<Shown parameter={day} initial={null} unsetLabel="The edition's first day" />);
    fireEvent.change(screen.getByLabelText("Age reference day"), { target: { value: "2027-01-01" } });
    expect(changes).toEqual(["STANDARD", true, "2027-01-01"]);
  });

  it("moves, removes and adds a list's values, each once", () => {
    changes.length = 0;
    render(<Shown parameter={ringLeague.parameters["standings.tiebreakers"]!} initial={["POINTS", "RING_DIFFERENCE", "COIN_TOSS"]} />);
    const order = () =>
      within(screen.getByRole("list", { name: "Tiebreakers in order" }))
        .getAllByRole("listitem")
        .map((item) => item.firstChild?.textContent);

    expect((screen.getByRole("button", { name: "Move Points up" }) as HTMLButtonElement).disabled).toBe(true);
    fireEvent.click(screen.getByRole("button", { name: "Move Toss of a coin up" }));
    expect(order()).toEqual(["1. Points", "2. Toss of a coin", "3. Ring difference"]);
    fireEvent.click(screen.getByRole("button", { name: "Remove Ring difference" }));

    // Only the values left out can be added, to the end.
    const add = screen.getByLabelText("Add to tiebreakers") as HTMLSelectElement;
    expect([...add.options].map((option) => option.text)).toEqual(["Ring difference", "Far rings"]);
    fireEvent.change(add, { target: { value: "FAR_RINGS" } });
    fireEvent.click(screen.getByRole("button", { name: "Add to the end" }));
    expect(order()).toEqual(["1. Points", "2. Toss of a coin", "3. Far rings"]);
    expect(changes).toEqual([
      ["POINTS", "COIN_TOSS", "RING_DIFFERENCE"],
      ["POINTS", "COIN_TOSS"],
      ["POINTS", "COIN_TOSS", "FAR_RINGS"],
    ]);
  });
});

describe("a number that is not whole or is written with an exponent", () => {
  it("keeps 1.5 as typed and refuses it, instead of taking 1", () => {
    changes.length = 0;
    render(<Shown parameter={youngest} initial={null} unsetLabel="No limit" />);
    fireEvent.change(screen.getByLabelText("Youngest age"), { target: { value: "1.5" } });
    expect(changes).toEqual([1.5]);
    expect(screen.getByText("Give a whole number.")).toBeTruthy();
  });

  it("reads 1e1 as 10, not 1", () => {
    changes.length = 0;
    render(<Shown parameter={youngest} initial={null} unsetLabel="No limit" />);
    fireEvent.change(screen.getByLabelText("Youngest age"), { target: { value: "1e1" } });
    expect(changes).toEqual([10]);
  });
});
