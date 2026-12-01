import { useEffect, useRef, useState } from "react";
import { startMicrosoftSignIn, type EntraProof } from "./entra-auth";

type Props = {
  disabled?: boolean;
  witnessChallenge?: string;
  onPendingChange?: (pending: boolean) => void;
  onComplete: (proof: EntraProof) => void | Promise<void>;
};

export default function MicrosoftSignIn({
  disabled,
  witnessChallenge,
  onPendingChange,
  onComplete,
}: Props) {
  const active = useRef<AbortController | null>(null);
  const [opening, setOpening] = useState(false);
  const [error, setError] = useState("");

  useEffect(() => () => {
    active.current?.abort();
    active.current = null;
  }, []);

  async function signIn() {
    if (active.current) return;
    const controller = new AbortController();
    active.current = controller;
    setOpening(true);
    onPendingChange?.(true);
    setError("");
    try {
      const proof = await startMicrosoftSignIn(controller.signal, witnessChallenge);
      if (!controller.signal.aborted) await onComplete(proof);
    } catch (error) {
      if (!controller.signal.aborted)
        setError(error instanceof Error ? error.message : "Unable to complete Microsoft sign-in.");
    } finally {
      if (active.current === controller) {
        active.current = null;
        setOpening(false);
        onPendingChange?.(false);
      }
    }
  }

  return (
    <div className="microsoft-sign-in">
      <button
        type="button"
        className="microsoft-sign-in-button"
        disabled={disabled || opening}
        onClick={signIn}
      >
        <span className="microsoft-sign-in-mark" aria-hidden="true" />
        {witnessChallenge ? "Witness with Microsoft" : "Sign in with Microsoft"}
      </button>
      {opening && (
        <div className="microsoft-sign-in-status">
          <p role="status">Finish signing in with Microsoft, then return to EMCore.</p>
          <button type="button" className="cancel-button" onClick={() => active.current?.abort()}>
            Cancel
          </button>
        </div>
      )}
      {error && <p className="error-note" role="alert">{error}</p>}
    </div>
  );
}
