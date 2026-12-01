import { useState, type FormEvent } from "react";
import { ClearInput, SearchSelect } from "./FormControls.jsx";
import { request } from "./api.js";
import MicrosoftSignIn from "./MicrosoftSignIn";

const emptyForm = {
  username: "",
  name: "",
  password: "",
  confirm: "",
  serviceName: "",
  licenseLevel: "Driver",
};

type LoginProps = {
  setupRequired: boolean;
  entraEnabled: boolean;
  onSignedIn: () => Promise<void>;
};

type ValueChange = { target: { value: string } };

export default function Login({ setupRequired, entraEnabled, onSignedIn }: LoginProps) {
  const [form, setForm] = useState(emptyForm),
    [signUp, setSignUp] = useState(false),
    [busy, setBusy] = useState(false),
    [microsoftPending, setMicrosoftPending] = useState(false),
    [error, setError] = useState("");
  const showSetup = signUp && setupRequired;
  const field = (key: keyof typeof emptyForm, label: string, type = "text") => (
    <label>
      {label}
      <ClearInput
        clearLabel={label}
        type={type}
        required
        minLength={signUp && type === "password" ? 12 : undefined}
        maxLength={type === "password" ? 128 : key === "username" ? 80 : undefined}
        value={form[key]}
        autoComplete={
          key === "username"
            ? "username"
            : type === "password"
              ? signUp
                ? "new-password"
                : "current-password"
              : undefined
        }
        onChange={(e: ValueChange) => setForm({ ...form, [key]: e.target.value })}
      />
    </label>
  );
  async function submit(e: FormEvent<HTMLFormElement>) {
    e.preventDefault();
    if (busy || microsoftPending) return;
    setError("");
    if (signUp && form.password !== form.confirm)
      return setError("Passwords do not match");
    setBusy(true);
    try {
      const { username, password, serviceName, name, licenseLevel } = form;
      const credentials = { username, password };
      if (signUp) {
        const account = { ...credentials, serviceName, name };
        await request(
          showSetup ? "auth/setup" : "auth/signup",
          showSetup ? { ...account, licenseLevel } : account,
        );
      } else {
        await request("auth/login", credentials);
      }
      await onSignedIn();
    } catch (e) {
      const message = (e as { message?: unknown } | null)?.message;
      setError(
        typeof message === "string"
          ? message
          : signUp ? "Unable to create your account." : "Unable to sign in.",
      );
    } finally {
      setBusy(false);
    }
  }

  function switchView() {
    setForm(emptyForm);
    setError("");
    setSignUp(!signUp);
  }

  return (
    <main className="login-page">
      <section className="login-card">
        <div className="login-brand">
          EMCore <small>INVENTORY</small>
        </div>
        <h1>
          {showSetup ? "Set up your service" : signUp ? "Create an agency workspace" : "Sign in"}
        </h1>
        {showSetup && (
          <p>
            Create the first Seacoast Admin. Existing stock will belong to this
            service.
          </p>
        )}
        {signUp && !showSetup && (
          <p>Create an EMCore account and a workspace with its own inventory.</p>
        )}
        {!signUp && !setupRequired && <p>Crew members, sign in with the account your agency provided.</p>}
        <div className="form-stack">
          {entraEnabled && !signUp && !setupRequired && (
            <MicrosoftSignIn
              disabled={busy}
              onPendingChange={setMicrosoftPending}
              onComplete={async (proof) => {
                await request("auth/entra/complete", proof);
                await onSignedIn();
              }}
            />
          )}
          <form className="form-stack" onSubmit={submit}>
            {signUp && field("serviceName", showSetup ? "Service name" : "Workspace name")}
            {signUp && field("name", "Your name")}
            {showSetup && (
              <label>
                Your clinical license
                <SearchSelect
                  clearLabel="Your clinical license"
                  value={form.licenseLevel}
                  onChange={(e: ValueChange) =>
                    setForm({ ...form, licenseLevel: e.target.value })
                  }
                >
                  {["Driver", "EMT", "AEMT", "Paramedic"].map((level) => (
                    <option key={level}>{level}</option>
                  ))}
                </SearchSelect>
              </label>
            )}
            {field("username", "Username")}
            {field("password", "Password", "password")}
            {signUp && (
              <>
                {field("confirm", "Confirm password", "password")}
                <p className="field-help">Use 12–128 characters.</p>
              </>
            )}
            {error && (
              <p className="error-note" role="alert">
                {error}
              </p>
            )}
            <button type="submit" className="action-primary" disabled={busy || microsoftPending}>
              {busy
                ? "Please wait…"
                : showSetup
                  ? "Create service & administrator"
                  : signUp ? "Create an agency workspace" : "Sign in"}
            </button>
          </form>
          <button
            type="button"
            className="cancel-button"
            disabled={busy || microsoftPending}
            onClick={switchView}
          >
            {signUp ? "Back to sign in" : "Create an agency workspace"}
          </button>
        </div>
      </section>
    </main>
  );
}
