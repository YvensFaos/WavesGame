/*
 * Copyright (c) 2026 Yvens R Serpa [https://github.com/YvensFaos/]
 *
 * This work is licensed under the MIT License.
 * To view a copy of this license, visit https://opensource.org/licenses/MIT
 * or see the LICENSE file in the root directory of this repository.
 */

using System;
using System.Collections;
using Core;
using Core.Recorder;
using Grids.Runtime;
using UI;
using UnityEngine;
using UUtils;

namespace Actors
{
    public class NavalActor : GridActor
    {
        [SerializeField] private ParticleSystem damageParticles;
        [SerializeField] private ParticleSystem missParticles;
        [SerializeField] private ParticleSystem destroyParticles;
        [SerializeField] private NavalActorType navalType;
        [SerializeField] protected FillBar healthBar;
        protected int internalID;

        protected virtual void Awake()
        {
            AssessUtils.CheckRequirement(ref healthBar, this);
        }

        protected override void Start()
        {
            base.Start();
            GenerateID();
        }

        private void GenerateID()
        {
            if (GameController.TryToGetSingleton(out var gameController))
            {
                internalID = gameController.AddLevelActor(this);
            }
        }

        public void ConfigureID(int id)
        {
            internalID = id;
        }

        public override bool TakeDamage(int damage)
        {
            damage = ClampDamage(damage);
            var destroyed = false;
            if (damage > 0)
            {
                destroyed = base.TakeDamage(damage);
                RecordDamage(damage);
                if (destroyed)
                {
                    RecordDeath();
                }

                UpdateHealthBar();
                AnimateDamage();
            }
            else
            {
                AnimateDamage(true);
            }

            return destroyed;
        }

        private void UpdateHealthBar()
        {
            var ratio = GetHealthRatio();
            healthBar.SetFillFactor(ratio, 1 - ratio);
        }

        public override void OverrideCurrentHealth(int newCurrentHealth)
        {
            base.OverrideCurrentHealth(newCurrentHealth);
            UpdateHealthBar();
        }

        public void TakeDirectDamage(int damage)
        {
            damage = ClampDamage(damage);
            base.TakeDamage(damage);
            UpdateHealthBar();
        }

        private int ClampDamage(int damage)
        {
            //TODO replace MaxValue with some more controlled value
            return Mathf.Clamp(damage, 0, int.MaxValue);
        }

        public void AnimateDamage(bool miss = false)
        {
            if (miss)
            {
                damageParticles.gameObject.SetActive(true);
                damageParticles.Play();
            }
            else
            {
                missParticles.gameObject.SetActive(true);
                missParticles.Play();
            }
        }

        /// <summary>
        /// Used by the DeathRecordEntry class and other mechanisms that might need to immediate
        /// destroy an actor instead of relying on the damage (non-deterministic) system.
        /// </summary>
        public void DestroyActorImmediate()
        {
            if (markedForDeath) return;
            DestroyActor();
        }

        protected override void DestroyActor()
        {
            markedForDeath = true;
            StartCoroutine(DestroyCoroutine());
            NotifyGameController();
        }

        protected virtual void NotifyGameController()
        {
            GameController.TryToUseGameController(gameController => { gameController.NotifyDestroyedActor(this); });
        }

        private IEnumerator DestroyCoroutine()
        {
            //Give one extra frame to wait for the damage particles to play before executing the death particles.
            yield return new WaitForEndOfFrame();
            DebugUtils.DebugLogMsg(
                $"Destroy {name} is waiting for particles to destroy itself... [{!damageParticles.gameObject.activeInHierarchy}, {damageParticles.isStopped}]",
                DebugUtils.DebugType.Verbose);
            yield return new WaitUntil(() =>
                !damageParticles.gameObject.activeInHierarchy && damageParticles.isStopped);
            var particles = Instantiate(destroyParticles, transform.position, Quaternion.identity);
            particles.Play();
            var totalTime = particles.main.duration;
            DebugUtils.DebugLogMsg($"Naval {name} being destroyed in {totalTime}.", DebugUtils.DebugType.Verbose);
            var removal = false;
            try
            {
                currentUnit.RemoveActor(this);
                removal = true;
            }
            catch (NullReferenceException e)
            {
                DebugUtils.DebugLogErrorMsg(
                    $"NullReference while destroying NavalActor. Unit: {currentUnit}. Actor: {this}.");
                DebugUtils.DebugLogException(e);
            }

            if (!removal) yield break;
            yield return new WaitForSeconds(totalTime);
            DebugUtils.DebugLogMsg($"Destroy {name} game object!", DebugUtils.DebugType.Verbose);
            Destroy(gameObject);
        }

        protected virtual MovementRecordEntry MakeNewMovementEntry(GridUnit moveFrom, GridUnit moveTo)
        {
            return new MovementRecordEntry(name, null, moveFrom.Index(), moveTo.Index());
        }

        protected virtual void RecordDamage(int damage)
        {
            if (!WavesRecorder.TryToGetSingleton(out var recorder)) return;
            recorder.RecordNewEntry(new DamageRecordEntry(name, Faction.GetNeutralFaction(), damage));
        }

        protected virtual void RecordDeath()
        {
            if (!WavesRecorder.TryToGetSingleton(out var recorder)) return;
            recorder.RecordNewEntry(new DeathRecordEntry(name, Faction.GetNeutralFaction()));
        }

        protected void RecordMovement(GridUnit moveFrom, GridUnit moveTo)
        {
            RecordMovement(MakeNewMovementEntry(moveFrom, moveTo));
        }

        private static void RecordMovement(MovementRecordEntry entry)
        {
            if (!WavesRecorder.TryToGetSingleton(out var recorder)) return;
            recorder.RecordNewEntry(entry);
        }

        protected void RecordStepEffect(GridActor stepActor, int damage)
        {
            if (!WavesRecorder.TryToGetSingleton(out var recorder)) return;
            recorder.RecordNewEntry(new StepEffectEntry(stepActor.name, name, damage));
        }

        public NavalActorType NavalType => navalType;

        public override string ToString()
        {
            return $"{base.ToString()}; navalType=[{navalType}]";
        }
    }
}