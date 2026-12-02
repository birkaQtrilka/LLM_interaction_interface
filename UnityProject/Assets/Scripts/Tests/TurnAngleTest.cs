
using System.Collections;
using UnityEngine;

public class TurnAngleTest : MyTest
{
    const float TimeoutSeconds = 10f;
    const float SettleSeconds = 0.75f;
    const float ToleranceDegrees = 3f;

    static readonly int TurnAngleHash = Animator.StringToHash("TurnAngle");
    static readonly int DoTurnHash = Animator.StringToHash("DoTurn");
    static readonly int TurnInPlaceHash = Animator.StringToHash("TurnInPlace");
    static readonly int HorizontalHash = Animator.StringToHash("Horizontal");
    static readonly int VerticalHash = Animator.StringToHash("Vertical");
    static readonly int MotionSpeedHash = Animator.StringToHash("MotionSpeed");

    NPC npc;
    GrabReceiver receiver;

    struct TurnCase
    {
        public float StartYaw;
        public float TurnAngle;

        public TurnCase(float startYaw, float turnAngle)
        {
            StartYaw = startYaw;
            TurnAngle = turnAngle;
        }
    }

    static readonly TurnCase[] Cases =
    {
        new TurnCase(0f, 60f),
        new TurnCase(0f, -60f),
        new TurnCase(0f, 90f),
        new TurnCase(0f, -90f),
        new TurnCase(0f, 135f),
        new TurnCase(0f, -135f),
        new TurnCase(0f, 170f),
        new TurnCase(0f, -170f),
        new TurnCase(300f, 90f),
        new TurnCase(45f, -120f),
        new TurnCase(350f, 45f)
    };

    void OnEnable()
    {
        npc = FindAnyObjectByType<NPC>();

        if (npc == null)
        {
            Debug.LogError("[TurnTest] No NPC found.");
            return;
        }

        if (npc.Anim == null || npc.Nav == null)
        {
            Debug.LogError("[TurnTest] NPC is missing its Animator or NavMeshAgent.");
            return;
        }

        receiver = npc.Anim.GetComponent<GrabReceiver>();

        if (receiver == null)
        {
            Debug.LogError("[TurnTest] No GrabReceiver found on the Animator object.");
            return;
        }

        StopAllCoroutines();
        StartCoroutine(RunTests());
    }

    void OnDisable()
    {
        StopAllCoroutines();

        if (receiver != null)
            receiver.EndTurnCorrection();

        if (npc != null && npc.Nav != null && npc.Nav.isOnNavMesh)
            npc.Nav.isStopped = false;
    }

    IEnumerator RunTests()
    {
        npc.Anim.SetFloat(HorizontalHash, 0f);
        npc.Anim.SetFloat(VerticalHash, 0f);
        npc.Anim.SetFloat(MotionSpeedHash, 1f);

        yield return new WaitForSeconds(0.5f);

        Debug.Log("[TurnTest] Starting turn precision tests.");

        int passed = 0;
        int failed = 0;

        foreach (TurnCase testCase in Cases)
        {
            yield return StartCoroutine(RunTurnCase(testCase));

            // Results are tracked through the case coroutine's result.
            // Each case logs its own result.
        }

        Debug.Log("[TurnTest] All turn cases completed.");
    }

    IEnumerator RunTurnCase(TurnCase testCase)
    {
        float startYaw = testCase.StartYaw;
        float turnAngle = testCase.TurnAngle;

        if (Mathf.Abs(turnAngle) < npc.AngleForLerpRotation)
        {
            Debug.LogWarning(
                $"[TurnTest] Skipping {turnAngle}° turn: below AngleForLerpRotation."
            );
            yield break;
        }

        npc.transform.rotation = Quaternion.Euler(0f, startYaw, 0f);

        yield return null;

        Vector3 direction =
            Quaternion.AngleAxis(turnAngle, Vector3.up) * npc.transform.forward;

        float measuredAngle =
            Vector3.SignedAngle(npc.transform.forward, direction, Vector3.up);

        float targetYaw =
            Quaternion.LookRotation(direction, Vector3.up).eulerAngles.y;

        bool turnFinished = false;

        yield return StartCoroutine(
            TurnSequence(measuredAngle, targetYaw, () => turnFinished = true)
        );

        float start = Time.time;

        while (!turnFinished && Time.time - start < TimeoutSeconds)
            yield return null;

        if (!turnFinished)
        {
            Debug.LogError(
                $"[TurnTest] FAILED: {turnAngle}° turn timed out."
            );

            receiver.EndTurnCorrection();
            npc.Nav.isStopped = false;
            yield break;
        }

        float errorAtEnd = YawError(targetYaw);

        yield return new WaitForSeconds(SettleSeconds);

        float errorSettled = YawError(targetYaw);

        bool passed =
            errorAtEnd <= ToleranceDegrees &&
            errorSettled <= ToleranceDegrees;

        string result = passed ? "PASSED" : "FAILED";

        Debug.Log(
            $"[TurnTest] {result} | " +
            $"Start={startYaw:F0}° | " +
            $"Turn={turnAngle:F0}° | " +
            $"Target={targetYaw:F1}° | " +
            $"EndError={errorAtEnd:F2}° | " +
            $"SettledError={errorSettled:F2}°"
        );

        npc.Nav.isStopped = false;
    }

    IEnumerator TurnSequence(
        float turnAngle,
        float targetYaw,
        System.Action onFinished)
    {
        npc.Nav.isStopped = true;

        npc.Anim.SetFloat(TurnAngleHash, turnAngle);
        npc.Anim.SetTrigger(DoTurnHash);

        receiver.BeginTurnCorrection(targetYaw);

        yield return Utils.MonitorAnimatorState(
            npc.Anim,
            TurnInPlaceHash,
            exitOnTransition: false
        );

        receiver.EndTurnCorrection();

        onFinished?.Invoke();
    }

    float YawError(float targetYaw)
    {
        return Mathf.Abs(
            Mathf.DeltaAngle(npc.transform.eulerAngles.y, targetYaw)
        );
    }
}
