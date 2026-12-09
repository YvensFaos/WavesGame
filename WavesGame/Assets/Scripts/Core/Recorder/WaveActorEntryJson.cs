/*
 * Copyright (c) 2026 Yvens R Serpa [https://github.com/YvensFaos/]
 *
 * This work is licensed under the MIT License.
 * To view a copy of this license, visit https://opensource.org/licenses/MIT
 * or see the LICENSE file in the root directory of this repository.
 */

using System;
using System.Collections.Generic;
using Actors;
using Grids.Runtime;
using UnityEngine;

namespace Core.Recorder
{
    [Serializable]
    public class WaveActorEntryJson
    {
        [SerializeField] public string name;
        [SerializeField] public SimpleVector2Int position;
        [SerializeField] public string direction;
        [SerializeField] public int areaOfEffect;
        [SerializeField] public int stepAreaDistance;
        [SerializeField] public float damage;
        [SerializeField] public List<SimpleVector2Int> affectedTiles;

        public WaveActorEntryJson(WaveActor waveActor)
        {
            name = waveActor.name;
            position = new SimpleVector2Int(waveActor.GetUnit().Index());
            affectedTiles = new List<SimpleVector2Int>();
            waveActor.GetUnitsAffectedByWaveAttack().ForEach(unit => affectedTiles.Add(new SimpleVector2Int(unit.Index())));
            direction = GridMoveTypeExtensions.GridMovementSymbol(waveActor.GetWaveDirection);
            areaOfEffect = waveActor.GetAreaOfEffect();
            stepAreaDistance = waveActor.GetStepAreaDistance();
            damage = waveActor.GetDamage();
        }
    }
}