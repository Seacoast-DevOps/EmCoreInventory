/// <reference types="vite/client" />

import { Capacitor, CapacitorHttp } from "@capacitor/core";

export const isNativeApp = Capacitor.isNativePlatform();

function nativeApiOrigin(): string {
  const configured = import.meta.env.VITE_EMCORE_API_ORIGIN;
  try {
    const origin = new URL(configured);
    if (
      origin.protocol === "https:" &&
      !origin.username &&
      !origin.password &&
      origin.pathname === "/" &&
      !origin.search &&
      !origin.hash
    ) {
      return origin.origin;
    }
  } catch {
    // A missing or malformed origin uses the same configuration message.
  }
  throw new Error(
    "Set VITE_EMCORE_API_ORIGIN to the EMCore server's HTTPS origin and rebuild the app.",
  );
}

export async function requestJson(path: string, payload?: unknown) {
  const url = `/api/${path}`;
  const headers = {
    "Content-Type": "application/json",
    "X-Requested-With": "EMCore",
  };
  const method = payload ? "POST" : "GET";

  if (isNativeApp) {
    const { data, status } = await CapacitorHttp.request({
      url: nativeApiOrigin() + url,
      method,
      headers,
      data: payload,
      responseType: "json",
      disableRedirects: true,
    });
    return { ok: status >= 200 && status < 300, status, data };
  }

  const response = await fetch(url, {
    method,
    headers,
    body: payload ? JSON.stringify(payload) : undefined,
  });
  return {
    ok: response.ok,
    status: response.status,
    data: await response.json(),
  };
}
