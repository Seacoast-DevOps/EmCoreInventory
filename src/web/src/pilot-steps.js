export const crewQuestion = "Which crew or location will use EMCore first?";

export const pilotSteps = [
  {
    id: "scope",
    title: "Choose the first crew",
    progress: "Choose the first crew and name the people responsible.",
    fields: [
      [
        "scope",
        crewQuestion,
        "textarea",
        "Include the station, shift, vehicle and containers going live. The crew will see this description.",
      ],
      ["owner", "Who owns the rollout?"],
      ["approver", "Who approves the medication setup?"],
      ["source", "What inventory record does the crew use today?"],
    ],
    links: [["services", "Companies / DEA", "services.view"]],
    confirmation:
      "The pilot scope, owners and current inventory record are correct.",
  },
  {
    id: "people",
    title: "Get people signed in",
    progress: "Pilot staff still need to verify their access.",
    guidance:
      "Open Users to provision the crew. Have representative users sign in on the device they will use on shift and check that they can reach their assigned work.",
    fields: [
      [
        "coverage",
        "Who checks stock, receives deliveries, witnesses and handles discrepancies? Who covers after hours?",
        "textarea",
      ],
    ],
    links: [["users", "Users", "users.view"]],
    confirmation:
      "The pilot staff have accounts and representative users tested their access on the shift device.",
  },
  {
    id: "storage",
    title: "Walk the storage locations",
    progress: "Walk the pilot containers and verify their seals.",
    guidance:
      "In the designer, compare the names and locations with the physical cabinets and kits. Check who can access each container and when its checks come due. Drug profiles can shorten the effective interval shown in Drug Checks.",
    fields: [],
    links: [
      ["designer", "Container / Storage Designer", "containers.view"],
      ["inventory", "Drug Checks", "inventory.view"],
    ],
    confirmation:
      "Do these containers and seal numbers match what the crew will find on shift?",
  },
  {
    id: "formulary",
    title: "Review what the crew carries",
    progress: "The pilot formulary still needs review.",
    guidance:
      "Compare each profile with the package in hand, including concentration, total labeled content and form. Check the par for each pilot container, the actions that require a witness and who can witness them. Receiving stock locks the profile’s identity fields.",
    fields: [["reviewer", "Who reviewed the pilot formulary?"]],
    links: [
      ["pars", "Manage Par Levels", "definitions.view"],
      ["tags", "Medication Tags", "tags.view"],
    ],
    confirmation:
      "The reviewer checked the physical labels, par levels and witness requirements.",
  },
  {
    id: "stock",
    title: "Reconcile opening stock",
    progress: "Opening stock still needs reconciliation.",
    guidance:
      "Count the selected containers, account for anything that moved during the count, and use Receive Stock and transfers for verified items. Scan an item and check its record and location. Refer partially used items and missing lot or expiration data to the inventory lead. Keep exceptions open until resolved. Never guess a value or enter a partial item as full.",
    fields: [
      ["counter", "Who performed the opening count?"],
      ["checker", "Who checked the count?"],
      ["countTime", "When was the inventory counted?", "datetime-local"],
      [
        "reconciliation",
        "Are there unresolved items in the pilot containers?",
        "resolution",
      ],
    ],
    links: [
      ["receive", "Receive Stock", "stock.create"],
      ["inventory", "Drug Checks and transfers", "inventory.view"],
      ["scan", "Scan a vial", "records.view"],
      ["discrepancies", "Discrepancies", "discrepancies.view"],
    ],
    confirmation:
      "The count, stock movements, and scanned item match the opening inventory.",
  },
  {
    id: "rehearsal",
    title: "Rehearse a handoff",
    progress: "Walk through a handoff on the shift device.",
    guidance:
      "On the pilot device, find the kit, locate a saved check and show how to resume it and report a missing item. Have the supervisor trace a use, waste and witness signoff. Walk through losing connectivity. Practice transactions belong in a training environment with sample stock. If one is unavailable, talk through each action without submitting it in live inventory.",
    fields: [
      ["reviewer", "Who reviewed the handoff?"],
      [
        "contact",
        "Who should the crew contact about a discrepancy?",
        "textarea",
        "Include how to reach the person on shift and after hours.",
      ],
      [
        "downtime",
        "What should the crew do if EMCore is unavailable?",
        "textarea",
        "These instructions and the contact above will appear in the crew’s handoff.",
      ],
    ],
    links: [
      ["inventory", "Drug Checks", "inventory.view"],
      ["logs", "Logs", "logs.view"],
    ],
    confirmation:
      "The incoming crew and reviewer walked through the handoff and downtime procedure.",
  },
  {
    id: "launch",
    title: "Go live",
    progress: "Preview the crew handoff and set the cutover time.",
    fields: [
      [
        "cutover",
        "When does EMCore become the working inventory record?",
        "datetime-local",
      ],
    ],
    links: [],
    confirmation:
      "I confirm the preceding six steps and approve this handoff for the selected company. Publishing preserves this launch record.",
  },
];
