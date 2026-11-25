import type { FormComponentProps } from "@kentico/xperience-admin-base";
import { FormItemWrapper } from "@kentico/xperience-admin-components";
import { CopyableValue } from "./CopyableValue";

type CopyableTextFormComponentProps = FormComponentProps<string>;

/*
 * Read-only text with a copy button, for values users paste into other systems (endpoint URL).
 * Server side: UIPages/FormComponents/CopyableTextComponent.cs.
 */
export const CopyableTextFormComponent = ({
  name,
  label,
  explanationText,
  value,
}: CopyableTextFormComponentProps) => (
  <FormItemWrapper label={label} explanationText={explanationText}>
    <CopyableValue value={value ?? ""} testId={`${name}-copyable`} />
  </FormItemWrapper>
);
