import type { PluginListenerHandle } from "@capacitor/core";
import { isNativeApp, requestJson } from "./api-transport";

export type EntraProof = { flow: string; code: string; verifier: string };

const appProtocol = "com.seacoastdevops.emcoreinventory:";
const tokenPattern = /^[0-9a-f]{64}$/;
const storageKeyPrefix = "emcore-entra:";
const timeoutMs = 5 * 60 * 1000;

function hex(bytes: Uint8Array): string {
  return Array.from(bytes, (byte) => byte.toString(16).padStart(2, "0")).join("");
}

function waitForBrowser(
  signal: AbortSignal,
  open: (receive: (code: string | null) => void) => void | Promise<void>,
): Promise<string> {
  return new Promise((resolve, reject) => {
    function finish(error?: Error, code?: string) {
      window.clearTimeout(timeout);
      signal.removeEventListener("abort", cancel);
      if (error) reject(error);
      else resolve(code!);
    }
    function cancel() {
      finish(new DOMException("Microsoft sign-in cancelled.", "AbortError"));
    }

    const timeout = window.setTimeout(
      () => finish(new Error("Microsoft sign-in timed out. Try again.")),
      timeoutMs,
    );
    if (signal.aborted) {
      cancel();
      return;
    }
    signal.addEventListener("abort", cancel, { once: true });
    Promise.resolve()
      .then(() =>
        open((code) => {
          if (code && tokenPattern.test(code)) finish(undefined, code);
          else finish(new Error("Microsoft sign-in was interrupted. Try again."));
        }),
      )
      .catch((error) => finish(
        error instanceof Error ? error : new Error("Unable to open Microsoft sign-in."),
      ));
  });
}

async function nativeCode(url: string, flow: string, signal: AbortSignal): Promise<string> {
  const [{ App }, { Browser }] = await Promise.all([
    import("@capacitor/app"),
    import("@capacitor/browser"),
  ]);
  let receive: ((code: string | null) => void) | undefined;
  const listener = await App.addListener("appUrlOpen", ({ url }) => {
    let callback: URL;
    try {
      callback = new URL(url);
    } catch {
      return;
    }
    if (
      callback.protocol === appProtocol &&
      callback.hostname === "entra" &&
      callback.pathname === "/complete" &&
      callback.searchParams.get("flow") === flow
    ) {
      receive?.(callback.searchParams.get("code"));
    }
  });
  let browserFinished: PluginListenerHandle | undefined;
  try {
    browserFinished = await Browser.addListener("browserFinished", () => receive?.(null));
    return await waitForBrowser(signal, async (onCode) => {
      receive = onCode;
      await Browser.open({ url });
    });
  } finally {
    await listener.remove().catch(() => {});
    await browserFinished?.remove().catch(() => {});
    await Browser.close().catch(() => {});
  }
}

async function webCode(
  url: string,
  flow: string,
  popup: Window,
  signal: AbortSignal,
): Promise<string> {
  if (new URL(url).origin !== window.location.origin) {
    throw new Error("Open EMCore at its configured HTTPS address to sign in with Microsoft.");
  }
  let receive: ((code: string | null) => void) | undefined;
  const onStorage = (event: StorageEvent) => {
    if (event.key === storageKeyPrefix + flow && event.newValue !== null) {
      receive?.(event.newValue);
    }
  };
  window.addEventListener("storage", onStorage);
  try {
    return await waitForBrowser(signal, (onCode) => {
      receive = onCode;
      popup.location.replace(url);
    });
  } finally {
    window.removeEventListener("storage", onStorage);
  }
}

export async function startMicrosoftSignIn(
  signal: AbortSignal,
  witnessChallenge?: string,
): Promise<EntraProof> {
  const popup = isNativeApp ? null : window.open("", "_blank", "popup,width=520,height=680");
  if (!isNativeApp && !popup) {
    throw new Error("Allow pop-ups for EMCore to open Microsoft sign-in.");
  }
  if (popup) popup.opener = null;

  try {
    const verifier = hex(crypto.getRandomValues(new Uint8Array(32)));
    const digest = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(verifier));
    const { ok, data } = await requestJson("auth/entra/start", {
      challenge: hex(new Uint8Array(digest)),
      native: isNativeApp,
      witnessChallenge,
    });
    if (!ok) throw new Error(data?.error || "Unable to open Microsoft sign-in.");

    const { flow, url } = data;
    if (typeof flow !== "string" || !tokenPattern.test(flow) || typeof url !== "string") {
      throw new Error("EMCore returned an invalid Microsoft sign-in request.");
    }
    const code = popup
      ? await webCode(url, flow, popup, signal)
      : await nativeCode(url, flow, signal);
    return { flow, code, verifier };
  } finally {
    popup?.close();
  }
}
