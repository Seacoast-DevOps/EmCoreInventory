import { useEffect, useRef, useState } from "react";
import { useAccess } from "./access-state.js";
import { request } from "./api.js";
import { ClearInput, ClearTextarea, SearchSelect } from "./FormControls.jsx";
import { crewQuestion, pilotSteps } from "./pilot-steps.js";

function localTime(value) {
  if (!value) return "";
  const date = new Date(value);
  return new Date(date.getTime() - date.getTimezoneOffset() * 60000)
    .toISOString()
    .slice(0, 16);
}

function nextStep(data) {
  return (
    pilotSteps.find(
      (step) =>
        !data.record?.steps[step.id]?.confirmation ||
        (step.id === "stock" && data.hasOpenDiscrepancies),
    ) ?? pilotSteps.at(-1)
  );
}

function confirmedBy(stamp) {
  return (
    stamp &&
    `Confirmed by ${stamp.name} · ${new Date(stamp.at).toLocaleString()}`
  );
}

function Handoff({ handoff }) {
  return (
    <article className="card pilot-handoff">
      <h2>{handoff.scope || "Pilot scope pending"}</h2>
      <ul>
        {handoff.containers.map((box) => (
          <li key={box.id}>
            {box.location} · {box.name}
          </li>
        ))}
      </ul>
      <p>
        {handoff.cutover
          ? `EMCore is the working inventory record for these containers beginning ${new Date(handoff.cutover).toLocaleString(undefined, { dateStyle: "full", timeStyle: "long" })}.`
          : "Choose the cutover time above."}
      </p>
      <p>
        Start in Drug Checks and select your assigned container. If the count
        differs, report the discrepancy from that container.
      </p>
      <h3>Who to contact</h3>
      <p>{handoff.contact || "Contact pending"}</p>
      <h3>If EMCore is unavailable</h3>
      <p>{handoff.downtime || "Downtime instructions pending"}</p>
    </article>
  );
}

function CrewGuide({ handoff, go }) {
  const { can } = useAccess();
  if (!handoff) return <p>The agency has yet to publish its handoff.</p>;
  const shortcuts = [
    ["inventory", "Open Drug Checks", can("inventory.view")],
    ["scan", "Scan a vial", can("records.view")],
    ["use", "Record medication use", can("medications.administer")],
    [
      "report",
      "Report a discrepancy",
      can("discrepancies.report") && can("inventory.view"),
    ],
    [
      "discrepancies",
      "Review discrepancies",
      can("discrepancies.view") && can("discrepancies.approve"),
    ],
  ];
  return (
    <>
      <Handoff handoff={handoff} />
      <div className="pilot-actions">
        {shortcuts
          .filter(([, , allowed]) => allowed)
          .map(([id, label]) => (
            <button key={id} className="cancel-button" onClick={() => go(id)}>
              {label}
            </button>
          ))}
      </div>
    </>
  );
}

function LaunchRecord({ record }) {
  return (
    <>
      <Handoff handoff={record.handoff} />
      <h2>Launch record</h2>
      {pilotSteps.map((step) => {
        const saved = record.steps[step.id];
        return (
          <details className="settings-card" key={step.id}>
            <summary>{step.title}</summary>
            <p>{confirmedBy(saved.confirmation)}</p>
            {step.fields.map(([key, label, type]) => (
              <p key={key}>
                <strong>{label}</strong>
                <br />
                {type === "datetime-local"
                  ? new Date(saved.fields[key]).toLocaleString()
                  : saved.fields[key]}
              </p>
            ))}
            {step.id === "storage" &&
              record.handoff.containers.map((box) => (
                <p key={box.id}>
                  {box.location} · {box.name}
                </p>
              ))}
            {saved.fields.notes && (
              <p>
                <strong>Private notes</strong>
                <br />
                {saved.fields.notes}
              </p>
            )}
          </details>
        );
      })}
    </>
  );
}

function Editor({ data, step, setStep, save, busy, go, message }) {
  const { can, entraEnabled } = useAccess();
  const saved = data.record.steps[step.id];
  const [fields, setFields] = useState(saved?.fields ?? {});
  const [ids, setIds] = useState(() =>
    (saved?.containerIds ?? []).filter((id) =>
      data.boxes.some((box) => box.id === id),
    ),
  );
  const index = pilotSteps.indexOf(step);
  const update = (key, value) =>
    setFields((current) => ({ ...current, [key]: value }));
  const draft = { step: step.id, fields, containerIds: ids };
  const launch = step.id === "launch";
  const storage = step.id === "storage";
  const stock = step.id === "stock";
  const priorReady = pilotSteps
    .slice(0, index)
    .every((item) => data.record.steps[item.id]?.confirmation);
  const stockBlocked = (stock || launch) && data.hasOpenDiscrepancies;
  const steps = data.record.steps;
  const preview = launch && {
    scope: steps.scope?.fields.scope ?? "",
    containers: data.boxes.filter((box) =>
      steps.storage?.containerIds.includes(box.id),
    ),
    cutover: fields.cutover ?? "",
    contact: steps.rehearsal?.fields.contact ?? "",
    downtime: steps.rehearsal?.fields.downtime ?? "",
  };
  const edited =
    Object.keys({ ...saved?.fields, ...fields }).some(
      (key) => (saved?.fields[key] || "") !== (fields[key] || ""),
    ) ||
    ids.length !== (saved?.containerIds.length ?? 0) ||
    ids.some((id) => !saved?.containerIds.includes(id));

  async function leave(action) {
    if (await save({ ...draft, action: "save" })) action();
  }

  async function confirm(event) {
    event.preventDefault();
    const result = await save({
      ...draft,
      action: launch ? "publish" : "confirm",
      ...(launch && { previewContainers: preview.containers }),
    });
    if (result && !launch) setStep(nextStep(result).id);
  }

  return (
    <form className="card pilot-editor form-stack" onSubmit={confirm}>
      <fieldset disabled={busy}>
        <label>
          Setup step
          <SearchSelect
            aria-label="Setup step"
            disabled={busy}
            className="form-select"
            value={step.id}
            onChange={(e) => {
              const id = e.target.value;
              if (id) leave(() => setStep(id));
            }}
          >
            {pilotSteps.map((item, i) => (
              <option key={item.id} value={item.id}>
                {i + 1}. {item.title}
                {item.id === "stock" && data.hasOpenDiscrepancies
                  ? " · Needs reconciliation"
                  : steps[item.id]?.confirmation
                    ? " · Confirmed"
                    : ""}
              </option>
            ))}
          </SearchSelect>
        </label>
        <h2>{step.title}</h2>
        {step.guidance && <p>{step.guidance}</p>}
        {step.id === "people" && entraEnabled && (
          <p>
            For Microsoft sign-in, link the provisioned user’s Microsoft Entra
            account in Users and test “Sign in with Microsoft” on the shift
            device.
          </p>
        )}
        <div className="pilot-actions">
          {step.links
            .filter(([, , permission]) => can(permission))
            .map(([id, label]) => (
              <button
                type="button"
                className="text-button"
                key={id}
                disabled={id === "receive" && !steps.formulary?.confirmation}
                onClick={() => leave(() => go(id))}
              >
                {label}
              </button>
            ))}
        </div>
        {storage && (
          <fieldset className="pilot-containers">
            <legend>Containers covered by this launch</legend>
            {data.boxes.map((box) => (
              <label key={box.id}>
                <input
                  type="checkbox"
                  checked={ids.includes(box.id)}
                  onChange={(e) =>
                    setIds(
                      e.target.checked
                        ? [...ids, box.id]
                        : ids.filter((id) => id !== box.id),
                    )
                  }
                />
                {box.location} · {box.name}
              </label>
            ))}
            {!data.boxes.length && (
              <p>Add the pilot containers in the designer to continue.</p>
            )}
          </fieldset>
        )}
        {step.fields.map(([key, label, type, hint]) => (
          <label key={key}>
            {label}
            {type === "textarea" ? (
              <ClearTextarea
                clearLabel={label}
                className="form-control"
                required
                maxLength={2000}
                value={fields[key] || ""}
                onChange={(e) => update(key, e.target.value)}
              />
            ) : type === "resolution" ? (
              <SearchSelect
                clearLabel={label}
                disabled={busy}
                className="form-select"
                required
                value={fields[key] || ""}
                onChange={(e) => update(key, e.target.value)}
              >
                <option value="">Choose count status</option>
                <option value="open">Yes, exceptions remain open</option>
                <option value="resolved">
                  No, all pilot stock is reconciled
                </option>
              </SearchSelect>
            ) : type === "datetime-local" ? (
              <ClearInput
                clearLabel={label}
                className="form-control"
                required
                type={type}
                value={localTime(fields[key])}
                onChange={(e) =>
                  update(
                    key,
                    e.target.value
                      ? new Date(e.target.value).toISOString()
                      : "",
                  )
                }
              />
            ) : (
              <ClearInput
                clearLabel={label}
                className="form-control"
                required
                maxLength={2000}
                value={fields[key] || ""}
                onChange={(e) => update(key, e.target.value)}
              />
            )}
            {hint && <small className="field-help">{hint}</small>}
          </label>
        ))}
        <label>
          Private notes (optional)
          <ClearTextarea
            clearLabel="Private notes"
            className="form-control"
            maxLength={2000}
            value={fields.notes || ""}
            onChange={(e) => update("notes", e.target.value)}
          />
        </label>
        {launch && (
          <>
            <h3>Preview Your First Shift</h3>
            <Handoff handoff={preview} />
          </>
        )}
        {stockBlocked && (
          <p className="error-note">
            Opening stock still needs reconciliation. Resolve open discrepancies
            in the pilot containers.
          </p>
        )}
        {saved?.confirmation && (
          <p>
            {confirmedBy(saved.confirmation)}
            {edited && " · Changes need confirmation"}
          </p>
        )}
        <p>{step.confirmation}</p>
        {!priorReady && (
          <p>Confirm the earlier steps before confirming this one.</p>
        )}
        <div className="pilot-actions">
          <button
            type="button"
            className="cancel-button"
            onClick={() => save({ ...draft, action: "save" })}
          >
            Save progress
          </button>
          <button
            className="action-primary"
            disabled={
              !priorReady ||
              stockBlocked ||
              (storage && !ids.length) ||
              (stock && fields.reconciliation !== "resolved")
            }
          >
            {launch ? "Confirm step and publish" : "Confirm step"}
          </button>
        </div>
        {message && <p role="status">{message}</p>}
      </fieldset>
    </form>
  );
}

export default function Onboarding({ page, go, stepId, setStep }) {
  const { access, isAdmin } = useAccess();
  const companyId = access.user.serviceId;
  const admin = isAdmin && page !== "crew";
  const [data, setData] = useState(null);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");
  const [reload, setReload] = useState(0);
  const [answer, setAnswer] = useState("");
  const mounted = useRef(false);
  useEffect(() => {
    let active = true;
    mounted.current = true;
    request(admin ? "onboarding" : "onboarding/crew")
      .then((result) => {
        if (result.companyId !== companyId)
          throw new Error(
            "The selected company changed. Refresh the page to continue.",
          );
        if (active) {
          setData(result);
          setAnswer(result.record?.steps.scope?.fields.scope ?? "");
        }
      })
      .catch((e) => {
        if (active) setError(e.message);
      });
    return () => {
      active = false;
      mounted.current = false;
    };
  }, [admin, companyId, reload]);

  async function save(payload) {
    setError("");
    setMessage("");
    setBusy(true);
    try {
      const result = await request("onboarding", {
        ...payload,
        companyId,
        expectedRevision: data.record?.revision ?? 0,
      });
      if (!mounted.current) return;
      setData(result);
      setMessage(
        payload.action === "confirm" ? "Step confirmed." : "Progress saved.",
      );
      return result;
    } catch (e) {
      if (mounted.current) setError(e.message);
    } finally {
      if (mounted.current) setBusy(false);
    }
  }

  const failure = error && (
    <div role="alert" className="error-note">
      {error}{" "}
      <button
        className="text-button"
        onClick={() => {
          setData(null);
          setError("");
          setMessage("");
          setReload((n) => n + 1);
        }}
      >
        Reload saved progress
      </button>
    </div>
  );
  if (!data) return failure || <p role="status">Loading handoff…</p>;
  const record = data.record;
  const handoff = record?.handoff || data.handoff;
  const next = nextStep(data);

  function openSetup(id) {
    setStep(id);
    go("setup");
  }

  if (page === "crew") return <CrewGuide handoff={handoff} go={go} />;
  if (page === "setup" && record) {
    if (handoff) return <LaunchRecord record={record} />;
    return (
      <>
        {failure}
        <Editor
          key={stepId || next.id}
          data={data}
          step={pilotSteps.find((s) => s.id === stepId) || next}
          setStep={setStep}
          save={save}
          busy={busy}
          go={go}
          message={message}
        />
      </>
    );
  }

  return (
    <>
      {failure}
      {handoff && (
        <section className="pilot-home card">
          <h2>Your First Shift</h2>
          <p>{handoff.scope}</p>
          <button className="action-primary" onClick={() => go("crew")}>
            Open shift handoff
          </button>
        </section>
      )}
      {admin &&
        (handoff ? (
          <button
            className="text-button pilot-entry"
            onClick={() => openSetup("launch")}
          >
            View launch record
          </button>
        ) : !record ? (
          <button
            disabled={busy}
            className="cancel-button pilot-entry"
            onClick={async () => {
              if (await save({ action: "start" })) openSetup("scope");
            }}
          >
            Start agency setup
          </button>
        ) : (
          <section className="pilot-home card form-stack">
            <h2>Set up your agency</h2>
            {next.id === "scope" && !record.steps.scope?.fields.scope ? (
              <>
                <label>
                  {crewQuestion}
                  <ClearInput
                    clearLabel={crewQuestion}
                    className="form-control"
                    disabled={busy}
                    maxLength={2000}
                    value={answer}
                    onChange={(e) => setAnswer(e.target.value)}
                  />
                </label>
                <button
                  className="action-primary"
                  disabled={busy}
                  onClick={async () => {
                    if (
                      !answer.trim() ||
                      (await save({
                        action: "save",
                        step: "scope",
                        fields: {
                          ...record.steps.scope?.fields,
                          scope: answer,
                        },
                      }))
                    )
                      openSetup("scope");
                  }}
                >
                  Continue setup
                </button>
              </>
            ) : (
              <>
                <p>{next.progress}</p>
                <button
                  className="action-primary"
                  onClick={() => openSetup(next.id)}
                >
                  Continue setup
                </button>
              </>
            )}
          </section>
        ))}
    </>
  );
}
