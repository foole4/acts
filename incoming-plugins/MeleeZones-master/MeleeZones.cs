using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using ExileCore2;
using ExileCore2.PoEMemory.Components;
using ExileCore2.PoEMemory.FilesInMemory.Animations;
using ExileCore2.PoEMemory.MemoryObjects;
using ExileCore2.Shared.Cache;
using ExileCore2.Shared.Enums;
using ExileCore2.Shared.Helpers;
using ExileCore2.Shared.Nodes;
using ImGuiNET;
using RectangleF = ExileCore2.Shared.RectangleF;
using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;

namespace MeleeZones;

public class MeleeZones : BaseSettingsPlugin<MeleeZonesSettings>
{
    public override bool Initialise() => true;
    private readonly ConditionalWeakTable<Entity, CachedValue<EntitySettings>> _settingsCache = [];

    public override void Render()
    {
        _camera = GameController.IngameState.Camera.Snapshot;
        var player = Entity.Player;
        var settingsList = GetSettingsList();
        foreach (var entity in GameController.EntityListWrapper.ValidEntitiesByType[EntityType.Monster].Prepend(player))
        {
            try
            {
                var settings = FindSettings(settingsList, entity);
                if (settings != null && settings.Show)
                {
                    ProcessEntity(entity, settings);
                }
            }
            catch (Exception ex)
            {
                DebugWindow.LogError($"Unable to process {entity}: {ex}");
            }
        }
    }

    private List<CustomEntitySettings> GetSettingsList()
    {
        return
        [
            ..Settings.CustomSettings.Content,
            new CustomEntitySettings
            {
                UniqueMonsters = new ToggleNode(true),
                Display = Settings.UniqueMonsters,
            },
            new CustomEntitySettings
            {
                RareMonsters = new ToggleNode(true),
                Display = Settings.RareMonsters,
            },
            new CustomEntitySettings
            {
                MagicMonsters = new ToggleNode(true),
                Display = Settings.MagicMonsters,
            },
            new CustomEntitySettings
            {
                NormalMonsters = new ToggleNode(true),
                Display = Settings.NormalMonsters,
            },
            new CustomEntitySettings
            {
                FriendlyMonsters = new ToggleNode(true),
                Display = Settings.FriendlyMonsters,
            },
            new CustomEntitySettings
            {
                Player = new ToggleNode(true),
                Display = Settings.Player,
            },
        ];
    }

    private static readonly ConditionalWeakTable<string, Func<string, bool>> TextMatchers = [];

    private Func<string, bool> GetMatcher(string filter)
    {
        return TextMatchers.GetValue(filter, f =>
        {
            if (string.IsNullOrWhiteSpace(f))
            {
                return _ => true;
            }

            var regex = new Regex(f, RegexOptions.IgnoreCase);
            return s => s != null && regex.IsMatch(s);

            //var regexes = f.Split('&').Select(x => x.StartsWith('!') ? (x[1..], true) : (x, false))
            //    .Select(x => (new Regex(x.Item1, RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Singleline), x.Item2)).ToList();
            //return s => regexes.All(r => r.Item2 ^ r.Item1.IsMatch(s));
        });
    }

    private EntitySettings FindSettings(List<CustomEntitySettings> candidates, Entity entity)
    {
        return _settingsCache.GetValue(entity, e =>
        {
            return new TimeCache<EntitySettings>(() =>
            {
                foreach (var settings in candidates)
                {
                    if (entity.Type == EntityType.Player)
                    {
                        if (!settings.Player.Value)
                        {
                            continue;
                        }
                    }
                    else if (entity.IsHostile)
                    {
                        var matchesRarity = entity.Rarity switch
                        {
                            MonsterRarity.White => settings.NormalMonsters.Value,
                            MonsterRarity.Magic => settings.MagicMonsters.Value,
                            MonsterRarity.Rare => settings.RareMonsters.Value,
                            MonsterRarity.Unique => settings.UniqueMonsters.Value,
                            _ => false,
                        };

                        if (!matchesRarity)
                        {
                            continue;
                        }
                    }
                    else
                    {
                        if (!settings.FriendlyMonsters.Value)
                        {
                            continue;
                        }
                    }


                    if (!GetMatcher(settings.EntityMetadataRegex)(entity.Metadata))
                    {
                        continue;
                    }

                    if (!GetMatcher(settings.SkillNameRegex)(entity.GetComponent<Actor>()?.CurrentAction?.Skill?.Name ?? ""))
                    {
                        continue;
                    }

                    return settings.Display;
                }

                return null;
            }, 50);
        })?.Value;
    }

    private void ProcessEntity(Entity entity, EntitySettings settings)
    {
        if (entity == null || !entity.IsValid) return;

        var entityPos = entity.Pos;
        var rotation = entity.GetComponent<Positioned>()?.Rotation ?? 0;
        var offsetScale = entity.GetComponent<Actor>()?.CurrentAction?.OffsetScale ?? 1;

        var animationController = entity.GetComponent<Actor>()?.AnimationController;
        var currentProgress = animationController?.RawAnimationProgress ?? 0;

        var meleeComponent = entity.GetComponent<Animated>()?.BaseAnimatedObjectEntity?.GetComponent<Melee>();
        if (settings.ShowMeleeDamageZones)
        {
            ProcessMeleeDamageZones(entity, settings, currentProgress, animationController, rotation, offsetScale, entityPos, meleeComponent);
        }

        if (settings.ShowAnimationEvents)
        {
            ProcessAnimationEvents(animationController, meleeComponent, currentProgress, rotation, offsetScale, entityPos, settings);
        }
    }

    private void ProcessAnimationEvents(AnimationController animationController, Melee meleeComponent, float currentProgress, float rotation, float offsetScale, Vector3 entityPos,
        EntitySettings settings)
    {
        if (animationController is { CurrentAnimationId: >= 0 })
        {
            if (offsetScale < 0.001 || offsetScale > 1000 || meleeComponent?.HasHitProcessors != true)
            {
                offsetScale = 1;
            }

            var entityPos2d = entityPos.Xy();
            foreach (var stage in animationController?.CurrentAnimation.AllStages ?? [])
            {
                if (currentProgress > stage.StageStart)
                {
                    continue;
                }

                if (stage.EventType != AnimationEventType.StandardEventType)
                {
                    continue;
                }

                if (stage.ContactRef.LengthSquared() > 0.01 && stage.ContactRef.LengthSquared() < 1e10)
                {
                    var direction = stage.ContactRef.Xy().RotateRadians(rotation) * offsetScale;
                    var right = direction.Normalized().Rotate90DegreesClockwise() * settings.AnimationEventLineThickness / 2;
                    var poly = new[] { entityPos2d + right, entityPos2d - right, entityPos2d + direction - right, entityPos2d + direction + right };
                    DrawPoly(poly.Select(x => WorldToScreen(x, entityPos)).ToList(), settings, PolyKind.AnimationEvent);
                }
                else if (stage.Position != Vector3.Zero)
                {
                    var direction = stage.Position.Xy().RotateRadians(rotation) * offsetScale;
                    var right = direction.Normalized().Rotate90DegreesClockwise() * settings.AnimationEventLineThickness / 2;
                    var poly = new[] { entityPos2d + right, entityPos2d - right, entityPos2d + direction - right, entityPos2d + direction + right };
                    DrawPoly(poly.Select(x => WorldToScreen(x, entityPos)).ToList(), settings, PolyKind.AnimationEvent);
                }
            }
        }
    }

    private void ProcessMeleeDamageZones(Entity entity, EntitySettings settings, float currentProgress, AnimationController animationController,
        float rotation, float offsetScale, Vector3 entityPos, Melee melee)
    {
        if (melee == null)
        {
            return;
        }

        var entityPos2d = entityPos.Xy();

        var patterns = melee.Patterns ?? [];
        foreach (var pattern in patterns)
        {
            var maxProgress = Math.Max(animationController?.MaxRawAnimationProgress ?? 1, 0.01);
            if (pattern.KeyFrames.All(x => x.ProgressStart < currentProgress / maxProgress))
            {
                continue;
            }

            var totalRotation = rotation + pattern.Rotation;

            var forward = (-Vector2.UnitY).RotateRadians(totalRotation);
            var right = new Vector2(-forward.Y, forward.X);
            var localOffset = (pattern.LocalOffset * offsetScale).RotateRadians(rotation);
            var offset = (pattern.Offset * offsetScale).RotateRadians(totalRotation);
            var totalOffset = localOffset + offset;

            var rectCenter = entityPos2d + totalOffset;
            var patternLength = pattern.Length * offsetScale;
            var patternWidth = pattern.Width * offsetScale;

            switch (pattern.Shape)
            {
                case AnimationMeleeShape.Circle:
                {
                    var halfAngle = pattern.Angle / 2;
                    List<Vector2> points = [rectCenter];
                    for (int i = 0; i < 100; i++)
                    {
                        var angle = totalRotation - halfAngle + (halfAngle * 2 * i / 99);
                        var circlePoint = (-Vector2.UnitY).RotateRadians(angle) * patternLength;
                        var point = rectCenter + circlePoint;
                        points.Add(point);
                    }

                    DrawPoly(points.Select(w => WorldToScreen(w, entityPos)).ToList(), settings, PolyKind.MeleeDamageZone);
                    if (Settings.Debugging)
                    {
                        Graphics.DrawLine(_camera.WorldToScreen(new Vector3(rectCenter + forward * patternLength / 2, entityPos.Z)),
                            _camera.WorldToScreen(new Vector3(entityPos2d, entityPos.Z)), 5, Color.Black, Color.White);
                        Graphics.DrawLine(_camera.WorldToScreen(new Vector3(entityPos2d + (-Vector2.UnitY).RotateRadians(rotation) * 100, entityPos.Z)),
                            _camera.WorldToScreen(new Vector3(entityPos2d, entityPos.Z)), 5, Color.Blue, Color.Yellow);
                    }

                    break;
                }
                case AnimationMeleeShape.Cone:
                {
                    List<Vector2> points = [rectCenter];
                    for (int i = 0; i < 2; i++)
                    {
                        var point = rectCenter + forward * patternLength + right * (i * 2 - 1) * MathF.Tan(pattern.Angle / 2) * patternLength;
                        points.Add(point);
                    }

                    DrawPoly(points.Select(w => WorldToScreen(w, entityPos)).ToList(), settings, PolyKind.MeleeDamageZone);
                    if (Settings.Debugging)
                    {
                        Graphics.DrawLine(_camera.WorldToScreen(new Vector3(rectCenter + forward * patternLength / 2, entityPos.Z)),
                            _camera.WorldToScreen(new Vector3(entityPos2d, entityPos.Z)), 5, Color.Black, Color.White);
                        Graphics.DrawLine(_camera.WorldToScreen(new Vector3(entityPos2d + (-Vector2.UnitY).RotateRadians(rotation) * 100, entityPos.Z)),
                            _camera.WorldToScreen(new Vector3(entityPos2d, entityPos.Z)), 5, Color.Blue, Color.Yellow);
                    }

                    break;
                }
                case AnimationMeleeShape.Rectangle:
                    var screenCorners = new Vector2[4];

                    for (int i = 0; i < 4; i++)
                    {
                        var xSize = pattern.Direction == AnimationMeleeDirection.Forward ? patternWidth / 2f : patternLength / 2f;
                        var ySize = pattern.Direction == AnimationMeleeDirection.Forward ? patternLength : patternWidth;
                        var sx = i == 1 || i == 2 ? -xSize : xSize;
                        var sy = (i & 2) == 0 ? 0 : ySize;

                        var corner = rectCenter + forward * sy + right * sx;
                        screenCorners[i] = corner;
                    }

                    DrawPoly(screenCorners.Select(w => WorldToScreen(w, entityPos)).ToList(), settings, PolyKind.MeleeDamageZone);
                    break;
                default:
                    if (Settings.Debugging)
                    {
                        Graphics.DrawCircleFilled(WorldToScreen(rectCenter, entityPos), 100, Color.Pink, 100);
                    }

                    break;
            }
        }
    }

    private Vector2 WorldToScreen(Vector2 w, Vector3 pos)
    {
        return _camera.WorldToScreen(new Vector3(w, pos.Z));
    }

    private Camera.CameraSnapshot _camera;

    private enum PolyKind
    {
        MeleeDamageZone,
        AnimationEvent,
    }

    private void DrawPoly(IReadOnlyCollection<Vector2> corners, EntitySettings settings, PolyKind kind)
    {
        var clipped = ClipToScreen(corners);
        if (clipped == null || clipped.Length < 3) return;

        var baseColor = kind switch
        {
            PolyKind.AnimationEvent => settings.AnimationEventColor.Value,
            PolyKind.MeleeDamageZone => settings.MeleeDamageZoneColor.Value,
        };
        var fill = baseColor.WithA((byte)(baseColor.A * settings.FillOpacity));
        if (fill.A > 0)
        {
            Graphics.DrawConvexPolyFilled(clipped, fill);
        }

        if (settings.EdgeThickness.Value > 0 && baseColor.A > 0)
        {
            Graphics.DrawPolyLine(clipped, baseColor, settings.EdgeThickness, ImDrawFlags.Closed);
        }
    }

    private Vector2[] ClipToScreen(IReadOnlyCollection<Vector2> corners)
    {
        var w = _camera.Width;
        var h = _camera.Height;
        var bounds = new RectangleF(0, 0, w, h).Inflated(200, 200);
        var valid = corners.Where(c => bounds.Contains(c)).ToList();
        return valid.Count >= 3 ? valid.ToArray() : null;
    }
}