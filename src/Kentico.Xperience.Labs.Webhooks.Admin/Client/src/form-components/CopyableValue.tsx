import {
  Button,
  ButtonColor,
  ButtonSize,
  Inline,
  Input,
  Spacing,
} from "@kentico/xperience-admin-components";
import { useCopyToClipboard } from "./useCopyToClipboard";

interface CopyableValueProps {
  readonly value: string;
  // Test id of the wrapper; the value is in its read-only input
  readonly testId: string;
}

// A read-only value with a copy button next to it.
export const CopyableValue = ({ value, testId }: CopyableValueProps) => {
  const { copied, copy } = useCopyToClipboard();

  return (
    <div data-testid={testId}>
      <Inline spacing={Spacing.M}>
        <Input value={value} readOnly />
        <Button
          label={copied ? "Copied" : "Copy"}
          icon={copied ? "xp-check" : "xp-doc-copy"}
          size={ButtonSize.S}
          color={ButtonColor.Secondary}
          disabled={value === ""}
          onClick={() => void copy(value)}
        />
      </Inline>
    </div>
  );
};
