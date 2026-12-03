from pydantic import BaseModel, Field

class ActionsRequestBody(BaseModel):
    message: str
    # Unity sends a snapshot object; curl can still send a string
    world: str | dict = ""
    # Empty skips the session log, so curl still works before Unity sends a session.
    session_id: str = ""
    log_directory: str = ""
    description: str = ""
    # Empty leaves the system prompt unchanged
    addressee: str = ""
    # Empty means the human spoke. Set when one NPC delivered a line to another
    speaker: str = ""

class ContextRequestBody(BaseModel):
    message: str
    session_id: str = ""
    log_directory: str = ""
    description: str = ""

class SessionRequestBody(BaseModel):
    session_id: str
    log_directory: str = ""
    description: str = ""

# The question text is stored with each answer, so the log can be read without the Unity code
class ScoreAnswer(BaseModel):
    question: str
    # 1 to 5, or 0 when the participant did not see that movement
    score: int

class OpenAnswer(BaseModel):
    question: str
    answer: str = ""

class FeedbackRequestBody(BaseModel):
    session_id: str
    scores: list[ScoreAnswer]
    open: list[OpenAnswer] = []
    log_directory: str = ""
    description: str = ""

class ErrorRequestBody(BaseModel):
    session_id: str
    message: str
    stack: str = ""
    log_directory: str = ""
    description: str = ""

class ScenarioCheckRequestBody(BaseModel):
    # Required, because an advance is written to this session's log
    session_id: str
    world: str = ""
    # Every event of the session, oldest first: spoken lines, finished and failed actions
    history: list[str] = Field(default_factory=list)
    log_directory: str = ""
    description: str = ""

class ScenarioCheckResponse(BaseModel):
    advanced: bool
    # True once the last checkpoint's condition is met. The case stays on that checkpoint
    finished: bool = False
    # The state the case is in after this check
    checkpoint: int
    name: str
    reason: str
    prompt_tokens: int = 0
    completion_tokens: int = 0

class UserFlags(BaseModel):
    position: bool = False
    rotation: bool = False
    neighbours: bool = False

class ObjectFlags(BaseModel):
    position: bool = False
    rotation: bool = False
    description: bool = False
    bounds: bool = False
    neighbours: bool = False
    reachable: bool = False

class ContextQuery(BaseModel):
    getSpots: bool = False
    getObjects: bool = False
    objectFlags: ObjectFlags = Field(default_factory=ObjectFlags)
    userFlags: UserFlags = Field(default_factory=UserFlags)
    # purely for logging, won't be used in game logic
    prompt_tokens: int = 0
    completion_tokens: int = 0

class ActionData(BaseModel):
    id: int = 0
    name: str
    agent: str
    parameters: list[str] = Field(default_factory=list)
    runAfter: list[int] = Field(default_factory=list)
    delayBefore: float = 0.0


class ActionsResponse(BaseModel):
    actions: list[ActionData] = Field(default_factory=list)
    prompt_tokens: int = 0
    completion_tokens: int = 0