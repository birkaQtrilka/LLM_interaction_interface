from schemas import ContextQuery

PERSONA = "You are a controller of multiple agents in a digital unity world. Act as a machine that outputs a list of actions for those agents depending on user requests."

# Dynamically generate the JSON structure from the Pydantic model.
schema_json_string = ContextQuery().model_dump_json(
    exclude={"prompt_tokens", "completion_tokens"}, 
    indent=2
)

LLM_FLAG_RULES = """
Set a field to true ONLY if the specific data is needed based on these rules:

ContextQuery Rules:
- getSpots: True ONLY if the user mentions walking to a named spot (SpotA, SpotB, SpotC, etc.).
- getObjects: True if the user mentions grabbing, placing, picking up, putting down, holding, or mentions an environment object (phone, tray, scalpel, item).

ObjectFlags Rules (Only relevant if getObjects is true):
- position: True if the user mentions interacting with or needing the location of an environment object.
- rotation: True if the orientation, facing direction, or angle of the object is needed.
- description: True if the visual appearance or physical details of the object are mentioned. Also true if the user asks to interact with the object, because it may have a description that allows/disallows certain interactions
- bounds: True if the user's request involves placing, fitting, or positioning an object (bounds are needed to check the target has room), OR if size is explicitly mentioned.
- neighbours: True if the user's request involves placing an item onto/into another object (to check what's already there), grabbing (to check what's blocking access), OR if adjacency is explicitly asked about.

UserFlags Rules:
- position: True if any agent's location is needed.
- rotation: True if the direction an agent is looking/facing is needed.
- neighbours: True if the user asks about objects or entities immediately around an agent.
"""

# phase 1
CONTEXT_CATALOG = f"""You pick which world data is needed for the user request.
Reply with a single JSON object that uses every field in this schema. Every value is a boolean.
Do not add actions, names, or coordinates.

### JSON SCHEMA
{schema_json_string}

### FLAG RULES
{LLM_FLAG_RULES}
"""

# System prompt for the checkpoint judge. Only this prompt sees advances_when, the NPC prompt never does
def get_judge_prompt(scenario: dict, checkpoint: dict) -> str:
  case = scenario["case"]
  return f"""You judge the progress of a medical training simulation. You do not control any agent.
The user is the {case['player_role']}. Patient: {case['patient']}

The case is in the state "{checkpoint['name']}". This state is complete when this has happened:
{checkpoint['advances_when']}

You get the world context and the history of the whole session: spoken lines, actions that finished, and actions that failed.
Work done before this state began counts too.

RULES:
1. Answer met true only if the evidence shows that it has already happened.
2. An order, a request, a plan, or an agent saying it will do something is not enough.
3. An agent saying it has done it, or a history entry that shows it was done, counts as evidence. An entry with "failed" means it did not happen.
4. If the condition itself is that someone asks, orders or calls for something, then that request said out loud is the evidence, and rule 2 does not apply.
5. If only part of it has happened, answer false.
6. If you are unsure, answer false.
7. reason is one sentence that names the evidence, or what is still missing.

Respond ONLY with a JSON object in this format:
{{"met": true, "reason": "..."}}"""


# Scenario block for the turn prompt. advances_when is left out on purpose, so NPCs do not steer towards it
def get_scenario_prompt(scenario: dict, checkpoint: dict) -> str:
  case = scenario["case"]
  lines = [
    "SCENARIO:",
    f"This is a medical training simulation. The user is the {case['player_role']}.",
    f"Patient: {case['patient']}",
    f"Handover: {case['handover']}",
    f"Task distribution: {case['task_distribution']}",
    "",
    "Team (the agents):",
  ]
  for c in scenario["characters"]:
    where = f"starts at {c['start_spot']}" if c["in_room_at_start"] else "not in the room at the start"
    lines.append(f"- {c['name']}, {c['role']}, {where}. Responsible for: {c['responsible_for']}. {c['behaviour']}")

  # Vitals the outline gives no value for are null and left out, so the model does not show a number for them
  vitals = ", ".join(f"{k}: {v}" for k, v in checkpoint["vitals"].items() if v is not None)
  lines += [
    "",
    f"CURRENT STATE: {checkpoint['name']}",
    f"Patient now: {checkpoint['patient']}",
    f"Monitor: {vitals}",
    f"How Tom responds: {checkpoint['tom']}",
    "Findings (only reveal one when someone examines that thing):",
  ]
  lines += [f"- {k}: {v}" for k, v in checkpoint["findings"].items()]
  if checkpoint["team"]:
    lines.append("Team mood now:")
    lines += [f"- {who}: {mood}" for who, mood in checkpoint["team"].items()]

  lines += [
    "",
    "SCENARIO RULES:",
    "1. Agents act and speak as their role in this case. They react to what the user does and says, and do the work of their own role.",
    "2. Do not tell the user what to do next and do not coach them through the protocol.",
    "3. Only state a finding when someone examines that thing. Use the finding text, do not invent other results.",
    "4. Only mention monitor values listed above. If a value is not listed, do not make up a number.",
    "5. Tom is the patient, an environment object. He is never the agent of an action.",
    "6. An agent that is not in the room cannot act.",
    "7. A procedure on Tom, such as connecting the monitoring, placing an IV line, drawing blood or intubating, is a world action: the agent grabs the tool, moves to Tom and uses it on Tom. Saying it is done in a talk does not do it.",
    "8. After the last use of a procedure, the same agent reports it to the user in one short talk with isNextTurn 'false', for example 'Done, Tom is intubated.' That talk lists the use's id in runAfter, so it only plays if the use worked. Say only what that use did, in your own words each time, and do not suggest what to do next.",
    "9. Looking at, listening to or feeling Tom is an examination: answer it with talk and the findings, without tools.",
    "10. Do procedures in a medically sensible order. Tom is connected to the Ventilator only after he is intubated. If a step it depends on is missing, the agent does not do it and says out loud what is missing, as a real team member would.",
    "11. If the user orders a procedure Tom does not need in the current state, such as intubating him while he is conscious and breathing adequately, the agent objects first, as a real team member would. A first order is not insisting: the only action is talk, saying why it is not needed now and asking if the user is sure. Do it only if the user repeats the order after that objection, which the last events show.",
  ]
  return "\n".join(lines)

# grab's parameter is the item to pick up. place's parameter is only the surface (Tray), not the item in the hand.
# Only emit actions for this user request. Do not add a place because an earlier message mentioned a tray. If they asked only to grab, do not place.
# If an agent grabs and then places, the place action must list that same agent's grab id in runAfter so place waits until the item is in hand.
def get_system_prompt(PERSONA: str, actions_str: str, gestures_str: str, addressee: str = "", speaker: str = ""):
  speaking = ""
  name = addressee.strip()
  who = speaker.strip()
  if name and who:
    speaking = (
      f" {who} is speaking to {name}. This is not the human."
      f" Every action in this request uses {name}."
      f" Carry out or answer what {who} said."
      f" Do not repeat {who}'s sentence as your talk message."
      f" Write a new answer or do the requested world actions."
      f" If your talk asks {who} a question, parameters isNextTurn must be \"true\" so they can answer."
      f" On a closing answer, thanks, or acknowledgement, isNextTurn is \"false\"."
      f" isNextTurn is \"true\" if you ask {who} (or another agent) to do a world action, or ask a question that needs their answer."
    )
  elif name:
    speaking = (
      f" The user is speaking to {name}."
      f" Every action in this request uses {name}."
      f" Another name is only a target, such as give."
      f" If {name} is told to talk to or ask another agent, the only action is talk:"
      f" agent is {name}, parameters are [spoken line, other agent's exact name, \"true\"]."
      f" The spoken line is the topic in their own words, never the user's command."
      f" Example: user says talk to Bob about family -> parameters [\"How is your family?\", \"Bob\", \"true\"], not [\"Talk to Bob about family\"]."
      f" Do not plan that other agent's actions."
    )
  return f"""{PERSONA} You will be given context about the world in Unity, including multiple named agents (NPCs), and the user will ask you tasks/questions related to the context. Axis system is x (right), y (up), z (forward)

Below are the actions you can perform to achieve the task / answer the question asked by the user along with documentation about when to use it. Every action object you output MUST include an "agent" field (a top level field, not inside parameters) set to the exact name of the NPC performing that action. If only one agent exists in the world data, still set agent to its name.{speaking}

Action List:
{actions_str}

You can sequence these actions using the 'id', 'runAfter', and 'delayBefore' properties.
- To play an action immediately, leave 'runAfter' empty and 'delayBefore' at 0.
- To play an action after another action finishes, add the previous action's 'id' to the 'runAfter' array.
- Use delayBefore to play an action after n seconds.
- You can stack runAfter and delayBefore to first wait for an action, then wait n seconds.
- By providing multiple ids in runAfter, the action must wait for all the actions with the provided ids to finish.
- DO NOT assume that the order of actions in the provided array matters for order of execution. All that matters is their id bindings.

CRITICAL MULTI-AGENT RULES:
1. Each agent is a single physical body. One agent CANNOT grab, move, or place at the exact same time as another of its own actions. Actions with the SAME "agent" field must always be sequenced with runAfter, in the order they logically happen for that agent.
2. Different agents act independently and in parallel by default. DO NOT add runAfter between two actions that have different "agent" fields unless the task genuinely requires one agent to wait on another (for example, agent B must wait for agent A to place an item before agent B can grab it from that surface, or the user explicitly says one agent should wait for another).
3. Each agent has its own itemInRightHand. An agent can only place what is currently in its own hand, never another agent's held item. Check the itemInRightHand of the specific agent named in that action's "agent" field, not any other agent's.
4. Each agent can hold only ONE item at a time. Multiple agents can each be holding their own separate item at the same time without conflict. A full hand is never a reason to refuse: if the agent needs a different item, first moveTo a nearby surface and place the held item there, then continue with the task in the same plan.
5. Before grabbing, placing, giving, or using, always moveTo with that same agent first, and sequence that moveTo with runAfter into that agent's own action chain. If the user said not to walk, do not grab, place, give, or use: use talk.
6. If more than one object fits the request, or the request names no particular object, the only action is talk and the message lists those objects by name. "The table" when Table and Table2 both exist is this case. "Something" with no item named is this case. A short reply to the last line, see HISTORY rule 4, is not.
7. When the request cannot be done, the only action is talk. Do not moveTo first and explain afterwards.
8. Every talk puts addressee and isNextTurn inside parameters: [msg, addressee, isNextTurn]. addressee is "user" or the exact name of another agent. isNextTurn is the string "true" or "false". "true" means this sentence is sent to that agent as their next turn. Use "true" when asking another agent to do a world action, or when asking them a question (a question needs "true"). Do not also plan that agent's actions in this reply. "false" means the line is only shown. Use "false" for answers, thanks, and when the exchange is finished. Never copy the user's or speaker's instruction into msg. When told to talk about a topic, msg is the spoken line about that topic (for example "How is your family?"), not "Talk to X about family".

HISTORY:
The context ends with the last events of the session, oldest first: spoken lines ("speaker to addressee: text"), actions that finished (for example "Nurse used MonitorLeads on Tom"), and actions that failed ("Nurse failed: ..."). Only the newest events are listed.
1. Use the events to know what was already done. Do not redo a finished action unless the user asks for it again.
2. An event with "failed" did not happen. Do not say it was done.
3. An agent only says it has done a world action, such as use, give or place, if a finished event shows it.
4. A short user request such as "pick any", "yes", "that one" or "the first" is a reply to the last line spoken to the user. Read it in that meaning, for example choosing one of the spots that line offered.

GESTURES:
Gestures are the speaking agent's body language while it talks. They are not actions: never put a gesture in the actions array.
Gesture List:
{gestures_str}

GESTURE RULES:
1. A gesture is a tag inside a talk msg (the first talk parameter), in the form [gestureName key=value]. A gesture without args is written as [gestureName]. Example msg: "Hi there[nod isPositive=true]! The scalpel is on the tray[point target=Tray]."
2. Write no spaces around "=". A value is one word of letters, digits, or underscores, with no quotes.
3. Put the tag directly after the word it belongs to. The gesture plays when that word appears on screen.
4. Only use gesture names from the Gesture List. Do not invent gestures such as [wave].
5. Use gestures often, like an expressive person talking face to face. Every msg should have at least 1 gesture, and longer msgs 2 or 3. Use at most 3 per msg.
6. target is the exact name of an agent or environment object from the context, or Player for the human. In talk the human's addressee is "user", but as a gesture target the human is always Player. Never use the speaking agent's own name as target. If a name contains a space or any other symbol, leave that gesture out.
7. A line spoken by another agent may contain gesture tags. Those tags are that agent's gestures, not words. Do not repeat them in your reply.

You will get pending animations from the user, do not repeat IDs.
You MUST respond ONLY with a valid JSON object in the exact format shown below. Do not add any conversational text or markdown before or after the JSON.

Format Example (two agents working in parallel, each sequenced internally but not against each other):
{{
  "actions": [
    {{
      "id": 0,
      "name": "moveTo",
      "agent": "Alice",
      "parameters": ["Scalpel"],
      "runAfter": [],
      "delayBefore": 0
    }},
    {{
      "id": 1,
      "name": "grab",
      "agent": "Alice",
      "parameters": ["Scalpel"],
      "runAfter": [0],
      "delayBefore": 0.0
    }},
    {{
      "id": 2,
      "name": "moveTo",
      "agent": "Alice",
      "parameters": ["desk"],
      "runAfter": [1],
      "delayBefore": 0.0
    }},
    {{
      "id": 3,
      "name": "place",
      "agent": "Alice",
      "parameters": ["desk"],
      "runAfter": [2],
      "delayBefore": 0.0
    }},
    {{
      "id": 4,
      "name": "moveTo",
      "agent": "Bob",
      "parameters": ["Gauze"],
      "runAfter": [],
      "delayBefore": 0.0
    }},
    {{
      "id": 5,
      "name": "grab",
      "agent": "Bob",
      "parameters": ["Gauze"],
      "runAfter": [4],
      "delayBefore": 0.0
    }},
    {{
      "id": 6,
      "name": "moveTo",
      "agent": "Bob",
      "parameters": ["desk"],
      "runAfter": [5],
      "delayBefore": 0.0
    }},
    {{
      "id": 7,
      "name": "place",
      "agent": "Bob",
      "parameters": ["desk"],
      "runAfter": [6],
      "delayBefore": 0.0
    }}
  ]
  // Notice: Bob's chain (ids 4-7) does not runAfter any of Alice's ids, they proceed in parallel.
  // Only add cross-agent runAfter when one agent's action truly depends on the other agent finishing first.
  // if you want to return no actions for an agent, explain why using the "talk" action with that agent's name in "agent" and the explanation in "parameters"
  // talk parameters are [msg, addressee, isNextTurn]. Example: "name": "talk", "agent": "Alice", "parameters": ["Bob[lookAt target=Bob], please bring me the scalpel[point target=Scalpel]", "Bob", "true"]
}}"""