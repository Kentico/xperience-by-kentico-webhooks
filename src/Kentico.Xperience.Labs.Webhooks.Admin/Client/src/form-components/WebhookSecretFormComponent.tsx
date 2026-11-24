import {
  type FormComponentProps,
  useFormComponentCommandProvider,
} from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  ButtonSize,
  Callout,
  CalloutPlacementType,
  CalloutType,
  FormItemWrapper,
  Inline,
  Spacing,
  Stack,
} from "@kentico/xperience-admin-components";
import { useState } from "react";
import { CopyableValue } from "./CopyableValue";

interface SecretState {
  readonly isSet: boolean;
  readonly hint: string;
  readonly createdWhen?: string | null;
  readonly previousExpiresWhen?: string | null;
  // False when this environment can't decrypt the stored secret (database from another environment)
  readonly canDecrypt?: boolean;
}

interface WebhookSecretFormComponentProps
  extends FormComponentProps<string>, SecretState {
  // "signing secret" or "API key"
  readonly secretName: string;
  // Whether the user has the Manage secrets permission
  readonly canManage: boolean;
}

interface CommandResult extends SecretState {
  readonly success: boolean;
  readonly secret?: string | null;
}

// Value of FormEditMode.Default (the enum of the form props is not exported by @kentico/xperience-admin-base)
const EDITABLE = "default";

const Commands = {
  Generate: "Generate",
  RevokePrevious: "RevokePrevious",
};

type Confirming = "rotate" | "revoke" | null;

const describe = (state: SecretState, secretName: string): string => {
  if (!state.isSet) {
    return `No ${secretName} yet.`;
  }
  const created = state.createdWhen ? `Set on ${state.createdWhen}` : "Set";
  return `${created}, ends with …${state.hint}.`;
};

/*
 * Shows a webhook secret's state (never its value), generates or rotates it with the Generate form component command,
 * and ends a rotation window early with RevokePrevious. The new value is shown once, here, with a copy button;
 * reloading the page hides it for good. Server side: UIPages/FormComponents/WebhookSecretComponent.cs.
 */
export const WebhookSecretFormComponent = (
  props: WebhookSecretFormComponentProps,
) => {
  const { label, explanationText, secretName, canManage, editMode } = props;
  const { executeCommand } = useFormComponentCommandProvider();
  const [state, setState] = useState<SecretState>({
    isSet: props.isSet,
    hint: props.hint,
    createdWhen: props.createdWhen,
    previousExpiresWhen: props.previousExpiresWhen,
    canDecrypt: props.canDecrypt,
  });
  const [revealed, setRevealed] = useState<string | null>(null);
  const [confirming, setConfirming] = useState<Confirming>(null);
  const [inProgress, setInProgress] = useState(false);

  const run = async (command: string) => {
    setInProgress(true);
    try {
      const result = await executeCommand<CommandResult>(props, command);
      if (result?.success) {
        setState(result);
        if (result.secret) {
          setRevealed(result.secret);
        }
      }
    } finally {
      setInProgress(false);
      setConfirming(null);
    }
  };

  const mode: string | undefined = editMode;
  const disabled =
    !canManage || inProgress || (mode !== undefined && mode !== EDITABLE);
  const undecryptable = state.isSet && state.canDecrypt === false;
  let action = `Generate ${secretName}`;
  if (undecryptable) {
    action = `Regenerate ${secretName}`;
  } else if (state.isSet) {
    action = `Rotate ${secretName}`;
  }

  const confirmation =
    confirming === "rotate" ? (
      <Callout
        type={CalloutType.QuickTip}
        placement={CalloutPlacementType.OnPaper}
        headline={`Rotate the ${secretName}?`}
        actionButton={
          <Inline spacing={Spacing.S}>
            <Button
              label="Rotate"
              size={ButtonSize.S}
              color={ButtonColor.Primary}
              inProgress={inProgress}
              disabled={disabled}
              onClick={() => void run(Commands.Generate)}
            />
            <Button
              label="Cancel"
              size={ButtonSize.S}
              color={ButtonColor.Secondary}
              disabled={inProgress}
              onClick={() => {
                setConfirming(null);
              }}
            />
          </Inline>
        }
      >
        Update the other system with the new value. The current value stays
        valid for a limited time so both can be used during the switch.
      </Callout>
    ) : (
      <Callout
        type={CalloutType.FriendlyWarning}
        placement={CalloutPlacementType.OnPaper}
        headline={`Revoke the previous ${secretName} now?`}
        actionButton={
          <Inline spacing={Spacing.S}>
            <Button
              label="Revoke"
              size={ButtonSize.S}
              color={ButtonColor.Primary}
              destructive
              inProgress={inProgress}
              disabled={disabled}
              onClick={() => void run(Commands.RevokePrevious)}
            />
            <Button
              label="Cancel"
              size={ButtonSize.S}
              color={ButtonColor.Secondary}
              disabled={inProgress}
              onClick={() => {
                setConfirming(null);
              }}
            />
          </Inline>
        }
      >
        Requests signed with the previous value fail from now on. Do this once
        the other system uses the new value.
      </Callout>
    );

  return (
    <div data-testid="webhook-secret">
      <FormItemWrapper
        label={label}
        explanationText={explanationText}
        statusText={describe(state, secretName)}
        inactiveMessage={
          canManage
            ? undefined
            : "You need the Manage secrets permission of this application."
        }
      >
        <Stack spacing={Spacing.M}>
          {undecryptable && (
            <Callout
              type={CalloutType.FriendlyWarning}
              placement={CalloutPlacementType.OnPaper}
              headline={`The ${secretName} can't be decrypted here`}
            >
              The database comes from another environment, or the encryption key
              changed. Requests can't be signed or verified until you generate a
              new {secretName} and give it to the other system.
            </Callout>
          )}
          {state.previousExpiresWhen && (
            <div data-testid="webhook-secret-previous">
              <Callout
                type={CalloutType.QuickTip}
                placement={CalloutPlacementType.OnPaper}
                headline="Rotation in progress"
              >
                {`Both values work. The previous ${secretName} expires at ${state.previousExpiresWhen}.`}
              </Callout>
            </div>
          )}
          {revealed !== null && (
            <Callout
              type={CalloutType.FriendlyWarning}
              placement={CalloutPlacementType.OnPaper}
              headline={`Copy the new ${secretName} now`}
            >
              It is shown only once. After you leave or reload this page, only
              its last characters are shown.
            </Callout>
          )}
          {revealed !== null && (
            <CopyableValue value={revealed} testId="webhook-secret-value" />
          )}
          {confirming !== null ? (
            confirmation
          ) : (
            <Inline spacing={Spacing.S}>
              <Button
                label={action}
                icon={state.isSet ? "xp-rotate-right" : "xp-key"}
                size={ButtonSize.S}
                color={
                  undecryptable ? ButtonColor.Primary : ButtonColor.Secondary
                }
                inProgress={inProgress}
                disabled={disabled}
                onClick={() => {
                  if (state.isSet && !undecryptable) {
                    setConfirming("rotate");
                  } else {
                    void run(Commands.Generate);
                  }
                }}
              />
              {state.previousExpiresWhen && (
                <Button
                  label="Revoke previous now"
                  icon="xp-times-circle"
                  size={ButtonSize.S}
                  color={ButtonColor.Secondary}
                  disabled={disabled}
                  onClick={() => {
                    setConfirming("revoke");
                  }}
                />
              )}
            </Inline>
          )}
        </Stack>
      </FormItemWrapper>
    </div>
  );
};
