using System.Collections;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

/// <summary>
/// Runs the turn-in-place sequence (SetFloat TurnAngle, SetTrigger DoTurn, BeginTurnCorrection,
/// MonitorAnimatorState, EndTurnCorrection) and checks the NPC's final yaw against the target yaw.
///
/// Setup:
///  - Create a scene at <see cref="TestScenePath"/> with a flat baked NavMesh and ONE NPC standing on it
///    (disable any AI/brain on that NPC so nothing else drives it during the test).
///  - Put this file in a PlayMode test assembly that references your game assembly and has the
///    Editor platform enabled (needed for EditorSceneManager).
/// </summary>
public class TurnPrecisionTests
{
    // ---- Configure ---------------------------------------------------------
    const string TestScenePath = "Assets/Tests/Playmode/Scenes/Proto_1_Scene.unity";
    const float ToleranceDegrees = 3f;   // default allowed error
    const float TimeoutSeconds = 10f;    // fail instead of hanging if the turn never finishes
    const float SettleSeconds = 0.75f;   // extra time to catch rotation applied while blending out
    // ------------------------------------------------------------------------

    static readonly int TurnAngleHash = Animator.StringToHash("TurnAngle");
    static readonly int DoTurnHash = Animator.StringToHash("DoTurn");
    static readonly int TurnInPlaceHash = Animator.StringToHash("TurnInPlace");
    static readonly int HorizontalHash = Animator.StringToHash("Horizontal");
    static readonly int VerticalHash = Animator.StringToHash("Vertical");
    static readonly int MotionSpeedHash = Animator.StringToHash("MotionSpeed");

    NPC npc;
    GrabReceiver receiver;
    bool turnFinished;

    [UnitySetUp]
    public IEnumerator SetUp()
    {
        yield return EditorSceneManager.LoadSceneAsyncInPlayMode(
            TestScenePath, new LoadSceneParameters(LoadSceneMode.Single));
        yield return null;

        npc = Object.FindFirstObjectByType<NPC>();
        Assert.IsNotNull(npc, $"No NPC found in {TestScenePath}");
        Assert.IsNotNull(npc.Anim, "NPC has no Animator");
        Assert.IsTrue(npc.Nav.isOnNavMesh, "NPC is not on a NavMesh, so nav.isStopped would misbehave");

        receiver = npc.Anim.GetComponent<GrabReceiver>();
        Assert.IsNotNull(receiver, "GrabReceiver must be on the same object as the Animator");

        // Let the animator settle into its default state
        npc.Anim.SetFloat(HorizontalHash, 0f);
        npc.Anim.SetFloat(VerticalHash, 0f);
        npc.Anim.SetFloat(MotionSpeedHash, 1f);
        yield return new WaitForSeconds(0.5f);
    }

    [TearDown]
    public void TearDown()
    {
        if (receiver != null) receiver.EndTurnCorrection();
        if (npc != null && npc.Nav != null && npc.Nav.isOnNavMesh) npc.Nav.isStopped = false;
    }

    // [TestCase] isn't supported on [UnityTest], so cases come from a ValueSource.
    // Non-zero start yaws check the 0/360 wraparound.
    public struct TurnCase
    {
        public float StartYaw, TurnAngle;
        public TurnCase(float startYaw, float turnAngle) { StartYaw = startYaw; TurnAngle = turnAngle; }
        public override string ToString() => $"start{StartYaw:F0}_turn{TurnAngle:F0}";
    }

    static readonly TurnCase[] Cases =
    {
        new TurnCase(0f, 60f),   new TurnCase(0f, -60f),
        new TurnCase(0f, 90f),   new TurnCase(0f, -90f),
        new TurnCase(0f, 135f),  new TurnCase(0f, -135f),
        new TurnCase(0f, 170f),  new TurnCase(0f, -170f),
        new TurnCase(300f, 90f), new TurnCase(45f, -120f), new TurnCase(350f, 45f),
    };

    [UnityTest]
    public IEnumerator TurnLandsWithinTolerance([ValueSource(nameof(Cases))] TurnCase testCase)
    {
        float startYaw = testCase.StartYaw;
        float turnAngle = testCase.TurnAngle;

        Assume.That(Mathf.Abs(turnAngle), Is.GreaterThanOrEqualTo(npc.AngleForLerpRotation),
            "Angle is below AngleForLerpRotation, so the script lerps instead of playing the turn animation");

        // Put the NPC at a known orientation
        npc.transform.rotation = Quaternion.Euler(0f, startYaw, 0f);
        yield return null;

        // Same inputs the real code derives from the target position
        Vector3 direction = Quaternion.AngleAxis(turnAngle, Vector3.up) * npc.transform.forward;
        float measuredAngle = Vector3.SignedAngle(npc.transform.forward, direction, Vector3.up);
        float targetYaw = Quaternion.LookRotation(direction, Vector3.up).eulerAngles.y;

        turnFinished = false;
        npc.StartCoroutine(TurnSequence(measuredAngle, targetYaw));

        float start = Time.time;
        while (!turnFinished && Time.time - start < TimeoutSeconds)
            yield return null;

        Assert.IsTrue(turnFinished, $"Turn did not finish within {TimeoutSeconds}s (state never exited?)");

        float errorAtEnd = YawError(targetYaw);

        // Rotation can still be applied while the animator blends out to the next state
        yield return new WaitForSeconds(SettleSeconds);
        float errorSettled = YawError(targetYaw);

        Debug.Log($"[TurnTest] start={startYaw:F0} turn={turnAngle:F0} target={targetYaw:F1} " +
                  $"errorAtEnd={errorAtEnd:F2} errorSettled={errorSettled:F2}");

        Assert.LessOrEqual(errorAtEnd, ToleranceDegrees,
            $"Yaw error right after the turn ended was {errorAtEnd:F2}° (tolerance {ToleranceDegrees}°) " +
            $"for a {turnAngle}° turn starting at {startYaw}°");
        Assert.LessOrEqual(errorSettled, ToleranceDegrees,
            $"Yaw error after settling was {errorSettled:F2}° (tolerance {ToleranceDegrees}°) " +
            $"for a {turnAngle}° turn starting at {startYaw}°");
    }

    // The sequence under test
    IEnumerator TurnSequence(float turnAngle, float targetYaw)
    {
        npc.Nav.isStopped = true;
        npc.Anim.SetFloat(TurnAngleHash, turnAngle);
        npc.Anim.SetTrigger(DoTurnHash);

        receiver.BeginTurnCorrection(targetYaw);

        yield return Utils.MonitorAnimatorState(npc.Anim, TurnInPlaceHash, exitOnTransition: false);

        receiver.EndTurnCorrection();
        turnFinished = true;
    }

    float YawError(float targetYaw) =>
        Mathf.Abs(Mathf.DeltaAngle(npc.transform.eulerAngles.y, targetYaw));
}