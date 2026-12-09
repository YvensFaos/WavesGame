/*
 * Copyright (c) 2026 Yvens R Serpa [https://github.com/YvensFaos/]
 *
 * This work is licensed under the MIT License.
 * To view a copy of this license, visit https://opensource.org/licenses/MIT
 * or see the LICENSE file in the root directory of this repository.
 */

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using Core;
using Core.Recorder;
using FALLA;
using FALLA.Helper;
using Grids.Runtime;
using Helper;
using Newtonsoft.Json;
using UnityEngine;
using UUtils;

namespace Actors.AI.LlmAI
{
    [Serializable]
    internal class LlmAction
    {
        public string reasoning = "";

        [JsonProperty(NullValueHandling = NullValueHandling.Include)] [JsonConverter(typeof(LenientIntArrayConverter))]
        public int[] movement = { -1, -1 };

        [JsonProperty(NullValueHandling = NullValueHandling.Include)] [JsonConverter(typeof(LenientIntArrayConverter))]
        public int[] attack = { -1, -1 };

        [JsonProperty("move_after_attack", NullValueHandling = NullValueHandling.Include)]
        [JsonConverter(typeof(LenientIntArrayConverter))]
        public int[] moveAfterAttack = { -1, -1 };

        public static Vector2Int GetAsVector2Int(LlmAINavalShip owner, int[] pair, string actionName)
        {
            if (pair is { Length: 2 }) return new Vector2Int(pair[0], pair[1]);
            RecordInvalidLlmAction(owner, pair, actionName);
            return new Vector2Int(-1, -1);
        }

        private static void RecordInvalidLlmAction(LlmAINavalShip owner, int[] pair, string actionName)
        {
            if (!WavesRecorder.TryToGetSingleton(out var recorder)) return;
            var pairString = pair == null ? "pair is null" : $"pair has length {pair.Length} != 2";
            var invalidResponse = new InvalidResponseEntry(owner.name, owner.GetFaction(),
                InvalidResponseType.InvalidAction, $"Invalid Llm Action {actionName}: {pairString}");
            recorder.RecordNewEntry(invalidResponse);
        }
    }

    public class LlmAINavalShip : AIBaseShip
    {
        [Header("LLM")] [SerializeField] private LlmSingleCallerObject llmSingleCaller;
        [SerializeField] private float requestTimeOutTimer = 1.0f;
        [SerializeField] private LlmPromptSo basePrompt;
        [SerializeField] private List<Faction> enemyFactions;

        protected override void Start()
        {
            base.Start();
            AssessUtils.CheckRequirement(ref llmSingleCaller, this);
            UpdateName();
        }

        public override void UpdateName()
        {
            var internalIDStr = internalID.ToString();
            var llmName = $"{llmSingleCaller.GetLlmType().ToString()}|{llmSingleCaller.GetModel()}";
            var factionName = GetFaction().name;
            name = $"LLM|{llmName}|{aiName}|{factionName}|{internalIDStr}";
        }

        private static bool IsValidLlmAction(Vector2Int action)
        {
            return action.x != -1 && action.y != -1;
        }

        protected override IEnumerator TurnAI()
        {
            //Wait two frames for the logger to get ready
            yield return null;

            var maxAttempts = 5;
            var breakTime = 5.0f;

            yield return new WaitForSeconds(0.05f);

            //TODO record the LLM delays and timers
            DebugUtils.DebugLogMsg($"Request Timer. Wait for {requestTimeOutTimer} seconds.",
                DebugUtils.DebugType.System);
            yield return new WaitForSeconds(requestTimeOutTimer);
            DebugUtils.DebugLogMsg($"Request Timer Finished.", DebugUtils.DebugType.System);

            var prompt = LlmAIPromptGenerator.GeneratePrompt(this, basePrompt, enemyFactions);
            DebugUtils.DebugLogMsg(prompt, DebugUtils.DebugType.Temporary);

            var retry = true;
            var faultyMessage = false;
            var result = "";
            var responseTimer = 0.0f;
            do
            {
                var stopwatch = Stopwatch.StartNew();
                DebugUtils.DebugLogMsg("Prompt sent...", DebugUtils.DebugType.Temporary);
                try
                {
                    llmSingleCaller.CallLlm(prompt);
                }
                catch (Exception e)
                {
                    DebugUtils.DebugLogMsg($"Exception: {e.Message}.",
                        DebugUtils.DebugType.Error);
                    responseTimer = StopTimer(stopwatch);
                    RecordInvalidResponse(InvalidResponseType.Exception, e.Message);
                    faultyMessage = true;
                }

                if (faultyMessage)
                {
                    DebugUtils.DebugLogMsg($"Faulty message! Retrying in {breakTime} seconds...",
                        DebugUtils.DebugType.Error);
                    yield return new WaitForSeconds(breakTime);
                    breakTime *= 1.25f;
                    continue;
                }

                yield return new WaitUntil(() => llmSingleCaller.IsReady());

                var llmGenericResponse = llmSingleCaller.GetResponse();
                if (!llmGenericResponse.success || string.IsNullOrEmpty(llmGenericResponse.response))
                {
                    var msg =
                        $"No response exception: {llmGenericResponse.response} Success:{llmGenericResponse.success}.";
                    DebugUtils.DebugLogMsg(
                        msg,
                        DebugUtils.DebugType.Error);

                    RecordInvalidResponse(InvalidResponseType.NoResponse, msg);
                    responseTimer = StopTimer(stopwatch);
                    DebugUtils.DebugLogMsg($"Retrying in {breakTime} seconds...", DebugUtils.DebugType.Error);
                    yield return new WaitForSeconds(breakTime);
                    breakTime *= 1.25f;
                    continue;
                }

                result = llmGenericResponse.response;
                responseTimer = StopTimer(stopwatch);
                retry = false;

                DebugUtils.DebugLogMsg($"Result received: [{result}].", DebugUtils.DebugType.Temporary);
            } while (retry && --maxAttempts >= 0);

            DebugUtils.DebugLogMsg(result, DebugUtils.DebugType.Verbose);

            var jsonResult = Sanitizer.ExtractJson(result);
            DebugUtils.DebugLogMsg(jsonResult, DebugUtils.DebugType.System);

            var actions = new LlmAction();
            try
            {
                actions = JsonConvert.DeserializeObject<LlmAction>(jsonResult);
            }
            catch (Exception e)
            {
                DebugUtils.DebugLogMsg($"Exception {e.Message}.", DebugUtils.DebugType.Error);
                RecordInvalidResponse(InvalidResponseType.InvalidOutput,
                    $"Output was: [{jsonResult}]. Error: {e.Message}.");
                DebugUtils.DebugLogErrorMsg(e.Message);
            }

            DebugUtils.DebugLogMsg(actions.reasoning, DebugUtils.DebugType.System);
            RecordReasoning(actions.reasoning, responseTimer);

            var shouldMove = false;
            var shouldAttack = false;
            var shouldMoveAfterAttack = false;
            var movement = new Vector2Int(-1, -1);
            var attack = new Vector2Int(-1, -1);
            var moveAfterAttack = new Vector2Int(-1, -1);

            var originalPosition = GetUnit().Index();
            var remainingMovement = shipData.stats.speed.Two;

            try
            {
                movement = LlmAction.GetAsVector2Int(this, actions.movement, "movement");
                attack = LlmAction.GetAsVector2Int(this, actions.attack, "attack");
                moveAfterAttack = LlmAction.GetAsVector2Int(this, actions.moveAfterAttack, "moveAfterAttack");
                RecordCommands(movement, attack, moveAfterAttack);

                shouldMove = IsValidLlmAction(movement);
                shouldAttack = IsValidLlmAction(attack);
                shouldMoveAfterAttack = IsValidLlmAction(moveAfterAttack);
            }
            catch (Exception e)
            {
                DebugUtils.DebugLogMsg($"Exception {e.Message}.", DebugUtils.DebugType.Error);
                DebugUtils.DebugLogErrorMsg(e.Message);
                RecordInvalidResponse(InvalidResponseType.InvalidOutput,
                    $"Output was: [{jsonResult}]. Error: {e.Message}.");
            }

            if (shouldMove)
            {
                yield return StartCoroutine(LlmMoveCoroutine(movement, actions.reasoning, remainingMovement));
                HideTiles();
            }

            if (shouldAttack)
            {
                yield return StartCoroutine(LlmAttackCoroutine(attack, actions.reasoning));
                HideTiles();
            }

            if (shouldMoveAfterAttack)
            {
                if (shouldMove)
                {
                    //Calculate the difference
                    var stepsTaken = Mathf.Abs(originalPosition.x - movement.x) +
                                     Mathf.Abs(originalPosition.y - movement.y);
                    remainingMovement = Mathf.Max(0, remainingMovement - stepsTaken);
                }

                yield return StartCoroutine(LlmMoveCoroutine(moveAfterAttack, actions.reasoning, remainingMovement,
                    true));
                HideTiles();
            }

            FinishAITurn();
            yield break;

            float StopTimer(Stopwatch stopwatch)
            {
                stopwatch.Stop();
                var elapsed = stopwatch.ElapsedMilliseconds;
                var timeText = $"Request response in {elapsed} ms.";
                DebugUtils.DebugLogMsg(timeText,
                    DebugUtils.DebugType.System);
                return elapsed;
            }
        }

        private IEnumerator LlmMoveCoroutine(Vector2Int moveToPosition, string reasoning, int remainingMovement,
            bool moveAfterAttack = false)
        {
            var canMove = GridManager.GetSingleton().CheckGridPosition(moveToPosition, out var moveGridUnit);
            var finishedMoving = false;

            DisplayMoveTiles(this, remainingMovement);
            yield return new WaitForSeconds(1.25f);
            var cursorController = CursorController.GetSingleton();
            cursorController.MoveToIndex(moveToPosition);
            yield return new WaitUntil(() => !cursorController.MovingAnimation());

            if (canMove)
            {
                var moved = MoveTo(moveGridUnit, _ => { finishedMoving = true; }, true);
                if (!moved)
                {
                    RecordFailedToMove(moveGridUnit.Index(), reasoning, moveAfterAttack);
                }
            }
            else
            {
                DebugUtils.DebugLogMsg($"Could not move to {moveToPosition}.", DebugUtils.DebugType.Error);
                finishedMoving = true;
                RecordFailedToMove(moveToPosition, reasoning, moveAfterAttack);
            }

            yield return new WaitUntil(() => finishedMoving);
        }

        private IEnumerator LlmAttackCoroutine(Vector2Int attackPosition, string reasoning)
        {
            while (TryToAct())
            {
                var hasValidTarget = GridManager.GetSingleton().CheckGridPosition(attackPosition, out var targetUnit);
                if (!hasValidTarget && targetUnit.ActorsCount() <= 0)
                {
                    RecordInvalidTargetChosen(targetUnit, reasoning);
                    continue;
                }

                var cannon = navalCannon.GetCannonSo;
                var canAttack = GridManager.GetSingleton()
                    .CanAttackFrom(currentUnit.Index(), attackPosition, cannon.targetAreaType, cannon.area, cannon.deadZone);

                DisplayAttackTiles(this);
                yield return new WaitForSeconds(1.25f);
                var cursorController = CursorController.GetSingleton();
                cursorController.MoveToIndex(attackPosition);
                yield return new WaitUntil(() => !cursorController.MovingAnimation());

                if (canAttack)
                {
                    DebugUtils.DebugLogMsg($"{name} attacks {targetUnit}!", DebugUtils.DebugType.System);
                    var damage = CalculateDamage();
                    RecordAttack(targetUnit.GetActor(), targetUnit, damage, reasoning);
                    kills = targetUnit.DamageActors(damage);
                    yield return new WaitForSeconds(1.5f);
                }
                else
                {
                    var cannotReachMsg = $"Cannot reach target at {targetUnit}.";
                    RecordCannotReachAttack(targetUnit.GetActor(), targetUnit, reasoning);
                    DebugUtils.DebugLogMsg(cannotReachMsg, DebugUtils.DebugType.Error);
                }
            }

            yield return null;
        }

        private void RecordCommands(Vector2Int movement, Vector2Int attack, Vector2Int moveAfterAttack)
        {
            if (!WavesRecorder.TryToGetSingleton(out var recorder)) return;
            var command = new CommandRecordEntry(name, GetFaction(), movement, attack, moveAfterAttack);
            recorder.RecordNewEntry(command);
        }

        private void RecordReasoning(string reasoning, float responseTime)
        {
            if (!WavesRecorder.TryToGetSingleton(out var recorder)) return;
            var reason = new ReasoningRecordEntry(name, GetFaction(), reasoning, responseTime);
            recorder.RecordNewEntry(reason);
        }

        private void RecordInvalidResponse(InvalidResponseType type, string message)
        {
            if (!WavesRecorder.TryToGetSingleton(out var recorder)) return;
            var invalidResponse = new InvalidResponseEntry(name, GetFaction(), type, message);
            recorder.RecordNewEntry(invalidResponse);
        }

        private void RecordCannotReachAttack(GridActor targetActor, GridUnit targetUnit, string reasoning)
        {
            if (!WavesRecorder.TryToGetSingleton(out var recorder)) return;
            var invalidCannotReachEntry = new InvalidAttemptRecordEntry(name, GetFaction(),
                InvalidAttemptType.OutOfReach, currentUnit.Index(),
                targetActor, targetUnit.Index(), reasoning);
            if (targetActor is WaveActor)
            {
                invalidCannotReachEntry.AppendComment($"Attacked a wave");
            }

            recorder.RecordNewEntry(invalidCannotReachEntry);
        }

        private void RecordFailedToMove(Vector2Int targetUnit, string reasoning, bool moveAfterAttack)
        {
            if (!WavesRecorder.TryToGetSingleton(out var recorder)) return;
            var invalidCannotReachEntry = new InvalidAttemptRecordEntry(name, GetFaction(),
                InvalidAttemptType.FailedToMove, currentUnit.Index(),
                null, targetUnit, reasoning);
            if (moveAfterAttack)
            {
                invalidCannotReachEntry.AppendComment($"Movement after attacking.");
            }

            recorder.RecordNewEntry(invalidCannotReachEntry);
        }

        public string GetLlmInfo()
        {
            return llmSingleCaller != null && llmSingleCaller.GetLlmType() != LlmType.Custom
                ? $"{llmSingleCaller.GetLlmType().ToString()}-{llmSingleCaller.GetModel()}-{basePrompt.name}"
                : "Utility";
        }

        public void SetCaller(LlmSingleCallerObject llmSingleCallerObject)
        {
            llmSingleCaller = llmSingleCallerObject;
        }

        public void ChangeBasePrompt(LlmPromptSo promptSo)
        {
            basePrompt = promptSo;
        }

        public void AddEnemyFaction(Faction faction)
        {
            enemyFactions.Add(faction);
        }

        public LlmPromptSo GetPrompt() => basePrompt;

        public LlmSingleCallerObject GetCaller() => llmSingleCaller;
    }
}