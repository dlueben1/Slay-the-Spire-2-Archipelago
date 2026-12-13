using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using MegaCrit.Sts2.Core.Unlocks;

namespace StS2AP.Patches;

/// <summary>
/// Shared plumbing for patches that swap one async game method's
/// <see cref="UnlockState.CharacterCardPools"/> lookup for an owner-scoped replacement, so AP
/// character locks don't limit its other-character choices.
/// </summary>
internal static class CharacterCardPoolLookup
{
    /// <summary>
    /// The compiler-generated body of an async method. A game update that changes the method
    /// fails the mod's startup rather than keep AP's character locks on its choices unnoticed.
    /// </summary>
    internal static MethodBase AsyncBody(MethodInfo? method, string description) =>
        (method == null ? null : AccessTools.AsyncMoveNext(method))
            ?? throw new MissingMethodException($"Could not locate {description}'s async body to patch.");

    /// <summary>
    /// Replaces the single CharacterCardPools lookup with a call to
    /// <paramref name="replacement"/>(unlockState, owner), where owner is the state machine's
    /// captured <c>this</c>. Passing the owner lets replicas resolve its player even when players
    /// share an UnlockState. The getter instruction keeps its labels and exception blocks.
    /// </summary>
    internal static IEnumerable<CodeInstruction> Replace(
        IEnumerable<CodeInstruction> instructions,
        MethodBase stateMachineBody,
        Type ownerType,
        MethodInfo replacement)
    {
        List<CodeInstruction> code = instructions.ToList();
        MethodInfo getter = AccessTools.PropertyGetter(typeof(UnlockState), nameof(UnlockState.CharacterCardPools));
        List<CodeInstruction> lookups = code.Where(instruction => instruction.Calls(getter)).ToList();
        FieldInfo? ownerField = AccessTools.Field(stateMachineBody.DeclaringType, "<>4__this");
        if (lookups.Count != 1 || ownerField?.FieldType != ownerType)
        {
            throw new InvalidOperationException(
                $"Could not safely replace {ownerType.Name} card pools (lookups={lookups.Count}, ownerField={ownerField != null}).");
        }

        int lookupIndex = code.IndexOf(lookups[0]);
        lookups[0].opcode = OpCodes.Ldarg_0;
        lookups[0].operand = null;
        code.InsertRange(lookupIndex + 1,
        [
            new CodeInstruction(OpCodes.Ldfld, ownerField),
            new CodeInstruction(OpCodes.Call, replacement),
        ]);
        return code;
    }
}
