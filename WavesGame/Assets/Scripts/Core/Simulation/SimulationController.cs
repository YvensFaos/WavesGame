/*
 * Copyright (c) 2026 Yvens R Serpa [https://github.com/YvensFaos/]
 *
 * This work is licensed under the MIT License.
 * To view a copy of this license, visit https://opensource.org/licenses/MIT
 * or see the LICENSE file in the root directory of this repository.
 */

using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Actors;
using Grids.Runtime;
using TMPro;
using UnityEngine;
using UUtils;

namespace Core.Simulation
{
    public enum SimulationOutcome
    {
        Victory,
        Draw
    }

    public class SimulationController : GameController
    {
        [SerializeField] private TextMeshProUGUI simulationText;
        [SerializeField] private TextMeshProUGUI versusText;
        [SerializeField] private bool showUid;

        private Dictionary<Faction, List<NavalShip>> _navalShips;

        private SimulationManager _simulationManager;
        private SimulationOutcome _outcome;
        private Faction _winningFaction;
        private bool _runningSimulation;
        private bool _interrupt;
        private bool _skip;
        
        public void Initialize(SimulationManager simulationManager,
            Dictionary<Faction, List<NavalShip>> navalShipsDictionary)
        {
            _simulationManager = simulationManager;
            _navalShips = navalShipsDictionary;
        }

        public Coroutine StartSimulation(int seed)
        {
            randomSeed = seed;
            controllerCoroutine = StartCoroutine(SimulationCoroutine());
            return controllerCoroutine;
        }

        private IEnumerator SimulationCoroutine()
        {
            _runningSimulation = true;
            running = true;
            yield return new WaitForEndOfFrame();
            //Wait for one frame for all elements to be initialized
            yield return null;

            Random.InitState(randomSeed);
            levelActors = FindObjectsByType<GridActor>(FindObjectsInactive.Exclude)
                .ToList();

            //Initialize level goal elements
            levelGoal.Initialize(levelActors);
            yield return null;

            turnText.text = "Turns - ";

            if (TurnManager.TryToGetSingleton(out var turnManager))
            {
                turnManager.Initialize();
            }

            var allNavalShips = new List<NavalShip>();
            levelNavalActors = new List<NavalActor>();
            levelActionableActors = new List<LevelActorPair>();
            foreach (var pair in _navalShips)
            {
                allNavalShips.AddRange(pair.Value);
                levelNavalActors.AddRange(pair.Value);
            }

            allNavalShips.Sort();

            levelActionableActors.AddRange(allNavalShips.Select(actor => new LevelActorPair(actor)));
            allNavalShips.ForEach(navalShip =>
            {
                DebugUtils.DebugLogMsg($"Creating actor UI {navalShip.name}", DebugUtils.DebugType.System);
                AddLevelActorToTurnBar(navalShip);
            });

            var firstActor = allNavalShips[0];
            var cursorController = CursorController.GetSingleton();
            cursorController.MoveToIndex(firstActor.GetUnit().Index());
            yield return 0.5f;

            if (TurnManager.TryToGetSingleton(out turnManager))
            {
                turnText.text = $"Turn = {turnManager.GetTurnNumber()}";
            }

            //Start level
            var enumerator = levelActionableActors.GetEnumerator();
            var continueLevel = true;

            var gridManager = GridManager.GetSingleton();
            RecordScenario(gridManager);

            while (continueLevel && running)
            {
                //There are no actors left. Finish the level cycle.
                if (actorTurnUIs.Count == 0)
                {
                    continueLevel = false;
                    continue;
                }

                while (enumerator.MoveNext() && running)
                {
                    // If the current is valid, then proceed with its turn.
                    if (!enumerator.Current) continue;
                    currentActor = enumerator.Current?.One;
                    endTurn = false;
                    if (currentActor is NavalShip navalShip)
                    {
                        var turnUI = GetActorTurnUI(navalShip);
                        turnUI.ToggleAvailability(true);

                        if (WavesInputTracer.TryToGetSingleton(out var inputTracer))
                        {
                            if (inputTracer is WavesInputTracer wavesInputTracer)
                            {
                                wavesInputTracer.SetCurrentNavalShip(navalShip);
                            }
                        }

                        // Move the cursor to the ship
                        if (cursorController.MovingAnimation())
                        {
                            DebugUtils.DebugLogMsg($"Cursor is still moving...", DebugUtils.DebugType.System);
                            yield return new WaitUntil(() => !cursorController.MovingAnimation());
                        }

                        cursorController.MoveToIndex(navalShip.GetUnit().Index());
                        yield return 0.75f;

                        // Waits for the ship's turn
                        navalShip.StartTurn();

                        // Waits for the ship's turn or if the game ends during the ship's turn (!running)
                        yield return new WaitUntil(() => endTurn || !running);

                        // Check if the naval ship was not destroyed during its own turn.
                        if (navalShip == null) continue;
                        navalShip.EndTurn();
                        yield return 0.25f;

                        if (enumerator.Current is { Two: true })
                        {
                            turnUI.ToggleAvailability(false);
                        }
                    }
                    else
                    {
                        yield return new WaitUntil(() => endTurn);
                    }

                    RecordScenario(gridManager);
                }

                enumerator.Dispose();
                if (TurnManager.TryToGetSingleton(out turnManager))
                {
                    turnManager.NextTurn();
                    turnText.text = $"Turn = {turnManager.GetTurnNumber()}";
                }

                var currentActors = levelActors.Where(actor => actor != null && actor is NavalActor)
                    .Select(actor => (NavalActor)actor).ToList();
                RecordGameState(currentActors);

                if (levelGoal.CheckGoal())
                {
                    continueLevel = false;
                }
                else
                {
                    //If there are no more enumerators ahead, then start from the beginning.
                    enumerator = levelActionableActors.GetEnumerator();
                }
            }

            enumerator.Dispose();
            running = false;
            _runningSimulation = false;
        }

        public override void NotifyDestroyedActor(NavalShip navalShip)
        {
            //Does not finish the level if the level controller is not controlling the game.
            if (!running) return;
            if (currentActor.Equals(navalShip))
            {
                //End current turn is for the actor being destroyed
                EndTurnForCurrentActor();
            }

            //Set the pair as false, so its level should be skipped.
            var actionPair = levelActionableActors.Find(pair => pair.One.Equals(navalShip));
            actionPair.Two = false;

            //Remove the naval ship from the list of active naval ships.
            levelNavalActors.Remove(navalShip);

            DebugUtils.DebugLogMsg($"Naval Ship: {navalShip.name} destroyed. Checking for level finish...",
                DebugUtils.DebugType.System);
            if (levelGoal.CheckGoalActor(navalShip))
            {
                //Game level goal was achieved
                _outcome = SimulationOutcome.Victory;
                var survivor = levelActionableActors.Find(pair => pair.Two);
                _winningFaction = survivor.One.GetFaction();
                DebugUtils.DebugLogMsg($"Winning Faction: {_winningFaction.name}!", DebugUtils.DebugType.System);
                FinishLevel(true);
            }

            if (levelGoal.CheckGameOver())
            {
                _outcome = SimulationOutcome.Draw;
                DebugUtils.DebugLogMsg($"Draw! No Winning Faction!", DebugUtils.DebugType.System);
                FinishLevel(false);
            }

            var actorTurnUI = actorTurnUIs.Find(turnUI => turnUI.NavalShip.Equals(navalShip));
            if (actorTurnUI == null) return;
            if (actorTurnUIs == null) return;
            actorTurnUIs.Remove(actorTurnUI);
            if (actorTurnUI.gameObject == null) return;
            Destroy(actorTurnUI.gameObject);
        }

        protected override void FinishLevel(bool win)
        {
            running = false;
        }

        public override void ResetController()
        {
            DebugUtils.DebugLogMsg("Resetting controller", DebugUtils.DebugType.System);
            StopCoroutine(controllerCoroutine);
            _simulationManager.InterruptSimulation();
            _runningSimulation = false;
        }

        public override void SkipController()
        {
            DebugUtils.DebugLogMsg("Skipping controller", DebugUtils.DebugType.System);
            StopCoroutine(controllerCoroutine);
            _simulationManager.SkipSimulation();
            _runningSimulation = false;
        }

        public void AddSimulationInfo(string simulationInfo, string versusInfo)
        {
            simulationText.text = $"{levelGoal.GetLevelMessage()}\n\n{simulationInfo}";
            versusText.text = showUid ? GameManager.GetSingleton().GetSessionUid() : versusInfo;
        }

        public void StopSimulation()
        {
            _runningSimulation = false;
            running = false;
            _interrupt = true;
        }

        public void SkipSimulation()
        {
            _runningSimulation = false;
            running = false;
            _skip = true;
        }

        public bool IsRunningSimulation() => _runningSimulation;

        public bool WasInterrupted() => _interrupt;
        public bool WasSkipped() => _skip;

        // ReSharper disable once ConvertToAutoPropertyWithPrivateSetter
        public SimulationOutcome Outcome => _outcome;

        // ReSharper disable once ConvertToAutoPropertyWithPrivateSetter
        public Faction WinningFaction => _winningFaction;
    }
}