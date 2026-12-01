import { spawn, spawnSync } from "node:child_process";
import { existsSync, mkdirSync, readFileSync } from "node:fs";
import { homedir } from "node:os";
import { join } from "node:path";
import { parseEnv } from "node:util";

const apiHttpUrl = "http://127.0.0.1:3001";
const apiHttpsUrl = "https://localhost:3443";
const useProcessGroups = process.platform !== "win32";
const children = [];
let shuttingDown = false;

function signalGroups(signal) {
  let groupExists = false;
  for (const child of children) {
    if (!child.pid) continue;
    try {
      process.kill(-child.pid, signal);
      groupExists = true;
    } catch (error) {
      if (error.code !== "ESRCH") throw error;
    }
  }
  return groupExists;
}

function shutdown(exitCode, signal = "SIGTERM") {
  if (shuttingDown) return;
  shuttingDown = true;
  process.exitCode = exitCode;

  if (!useProcessGroups) {
    for (const child of children) {
      if (!child.pid || child.exitCode !== null || child.signalCode !== null) continue;
      const killer = spawn("taskkill", ["/pid", String(child.pid), "/T", "/F"], { stdio: "ignore" });
      killer.on("error", () => child.kill());
    }
    return;
  }

  // A watcher can exit before its workers. Check the whole group until it is gone.
  if (!signalGroups(signal)) return;
  const deadline = Date.now() + 3000;
  const check = setInterval(() => {
    if (!signalGroups(0)) {
      clearInterval(check);
    } else if (Date.now() >= deadline) {
      signalGroups("SIGKILL");
      clearInterval(check);
    }
  }, 50);
}

function start(name, command, args, env = process.env) {
  const child = spawn(command, args, {
    detached: useProcessGroups,
    env,
    stdio: ["ignore", "inherit", "inherit"],
  });
  children.push(child);
  child.on("exit", (code) => shutdown(code ?? 1));
  child.on("error", (error) => {
    console.error(`Unable to start ${name}`, error.message);
    shutdown(1);
  });
}

function hasKestrelEndpoints(env) {
  return Object.keys(env).some((name) => name.toLowerCase().startsWith("kestrel__endpoints__"));
}

function apiEnvironment() {
  const localEnv = existsSync(".env") ? parseEnv(readFileSync(".env", "utf8")) : {};
  const env = { ...localEnv, ...process.env };
  if (hasKestrelEndpoints(env)) {
    return env;
  }

  const certificateDir = join(homedir(), ".aspnet", "emcore-https");
  const certificate = join(certificateDir, "localhost.pem");
  const key = join(certificateDir, "localhost-key.pem");
  if (!existsSync(certificate) || !existsSync(key)) {
    const mkcert = spawnSync("mkcert", ["-CAROOT"], { stdio: "ignore" });
    if (mkcert.status !== 0) {
      console.log("Local HTTPS is unavailable. Install mkcert to enable " + apiHttpsUrl + ".");
      return env;
    }

    try {
      mkdirSync(certificateDir, { recursive: true, mode: 0o700 });
      const generated = spawnSync(
        "mkcert",
        ["-cert-file", certificate, "-key-file", key, "localhost"],
        { stdio: "inherit" },
      );
      if (generated.status !== 0) {
        console.error("Unable to create the local HTTPS certificate. Starting the HTTP API.");
        return env;
      }
    } catch (error) {
      console.error("Unable to create the local HTTPS certificate:", error.message);
      return env;
    }
  }

  return {
    ...env,
    Kestrel__Endpoints__Http__Url: apiHttpUrl,
    Kestrel__Endpoints__Https__Url: apiHttpsUrl,
    Kestrel__Endpoints__Https__Certificate__Path: certificate,
    Kestrel__Endpoints__Https__Certificate__KeyPath: key,
  };
}

process.on("SIGINT", () => shutdown(130, "SIGINT"));
process.on("SIGTERM", () => shutdown(143));
process.on("SIGHUP", () => shutdown(129));

const serverEnv = apiEnvironment();
start("dotnet watch", "dotnet", [
  "watch",
  "--project",
  "src/api/EmCoreInventory.Api.csproj",
  "run",
  "--no-launch-profile",
  ...(hasKestrelEndpoints(serverEnv) ? [] : ["--urls", apiHttpUrl]),
], serverEnv);

if (!process.argv.includes("--server-only")) {
  start("Vite", process.execPath, [process.env.npm_execpath, "run", "dev:client"]);
}
