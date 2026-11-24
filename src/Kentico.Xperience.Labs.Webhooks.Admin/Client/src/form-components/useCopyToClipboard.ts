import { useCallback, useEffect, useState } from "react";

const COPIED_RESET_MS = 2000;

// Copies text to the clipboard; `copied` is true for a short time after a successful copy.
export const useCopyToClipboard = (): {
  readonly copied: boolean;
  readonly copy: (text: string) => Promise<void>;
} => {
  const [copied, setCopied] = useState(false);

  useEffect(() => {
    if (!copied) {
      return undefined;
    }
    const timer = window.setTimeout(() => {
      setCopied(false);
    }, COPIED_RESET_MS);
    return () => {
      window.clearTimeout(timer);
    };
  }, [copied]);

  const copy = useCallback(async (text: string) => {
    try {
      await navigator.clipboard.writeText(text);
      setCopied(true);
    } catch (error) {
      // Clipboard access can be denied (insecure context, permissions); the value stays selectable.
      console.warn("Could not copy to the clipboard.", error);
    }
  }, []);

  return { copied, copy };
};
