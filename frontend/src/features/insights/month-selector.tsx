import { Field } from "@/components/ui/field";
import { Input } from "@/components/ui/input";
export function MonthSelector({
  value,
  onChange,
}: {
  value: string;
  onChange: (value: string) => void;
}) {
  return (
    <Field id="insight-month" label="Month">
      <Input
        type="month"
        value={value}
        onChange={(event) => onChange(event.target.value)}
      />
    </Field>
  );
}
