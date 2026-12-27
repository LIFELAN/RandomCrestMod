# Run with PowerShell 7 after a local Release build. Only reads metadata, never loads the game.
[CmdletBinding()]
param(
    [string]$GameFolder,
    [string]$Plugin = "$PSScriptRoot/../bin/Release/netstandard2.1/RandomCrestMod.dll",
    [string]$Cecil,
    [switch]$Portable
)
$ErrorActionPreference = 'Stop'
if (!$GameFolder) {
    $settings = [xml](Get-Content "$PSScriptRoot/../SilksongPath.props" -Raw)
    $GameFolder = $settings.Project.PropertyGroup.SilksongFolder
}
if (!$Cecil) {
    $cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { "$HOME/.nuget/packages" }
    $Cecil = (Get-ChildItem "$cache/mono.cecil/*/lib/netstandard2.0/Mono.Cecil.dll" |
        Sort-Object FullName | Select-Object -Last 1).FullName
}
Add-Type -Path $Cecil
$managed = Join-Path $GameFolder 'Hollow Knight Silksong_Data/Managed'
$modules = @{}
function Get-GameMethod([string]$TypeName, [string]$MethodName) {
    $methods = @($modules['Assembly-CSharp'].GetType($TypeName).Methods |
        Where-Object { $_.Name -ceq $MethodName })
    if ($methods.Count -ne 1) { throw "Expected one $TypeName.$MethodName" }
    return $methods[0]
}
function Test-CallSequence($Method, [string]$Pattern) {
    $body = ($Method.Body.Instructions | ForEach-Object { "$($_.OpCode) $($_.Operand)" }) -join "`n"
    if ([regex]::Matches($body, $Pattern).Count -ne 1) {
        throw "Review IL in $Method for $Pattern"
    }
}
try {
    $mod = [Mono.Cecil.ModuleDefinition]::ReadModule((Resolve-Path $Plugin).Path)
    foreach ($name in 'Assembly-CSharp','Assembly-CSharp-firstpass','PlayMaker','TeamCherry.Localization',
        'TeamCherry.SharedUtils','TeamCherry.TK2D','UnityEngine.CoreModule') {
        $modules[$name] = [Mono.Cecil.ModuleDefinition]::ReadModule("$managed/$name.dll")
    }

    # Check targets and named arguments, including private targets absent from Roslyn metadata.
    $count = 0
    foreach ($type in $mod.Types) {
        foreach ($method in $type.Methods) {
            $attrs = @($method.CustomAttributes) + @($type.CustomAttributes)
            if (!($attrs.AttributeType.Name -match '^Harmony(Prefix|Postfix|Transpiler|Finalizer)$')) { continue }
            foreach ($patch in $attrs) {
                $argsList = $patch.ConstructorArguments
                if ($patch.AttributeType.Name -ne 'HarmonyPatch' -or !$argsList.Count) { continue }
                $ref = $argsList[0].Value
                $target = $modules[$ref.Scope.Name].GetType($ref.FullName)
                $name = $argsList[1].Value
                $signature = $null
                foreach ($arg in $argsList) {
                    if ($arg.Type.Name -eq 'Type[]') {
                        $signature = ($arg.Value | ForEach-Object { $_.Value.FullName }) -join ','
                    }
                    if ($arg.Type.Name -eq 'MethodType' -and $arg.Value -eq 1) { $name = "get_$name" }
                }
                $matchesFound = @($target.Methods | Where-Object {
                    $_.Name -ceq $name -and ($null -eq $signature -or
                        ($_.Parameters.ParameterType.FullName -join ',') -ceq $signature)
                })
                if ($matchesFound.Count -ne 1) { throw "Check $target.$name($signature) for $method" }
                $original = $matchesFound[0]
                foreach ($param in $method.Parameters) {
                    if ($param.Name.StartsWith('__') -or $param.Name -eq 'instructions') { continue }
                    $source = $original.Parameters.Where({ $_.Name -ceq $param.Name })
                    if (!$source -or $source[0].ParameterType.FullName.TrimEnd('&') -cne $param.ParameterType.FullName.TrimEnd('&')) {
                        throw "Parameter $param changed in $original"
                    }
                }
                $count++
            }
        }
    }
    $bound = $modules['Assembly-CSharp'].GetType('ToolItemManager').Methods.Where({
        $_.Name -eq 'GetBoundAttackTool' -and
        ($_.Parameters.ParameterType.FullName -join ',') -ceq 'AttackToolBinding,ToolEquippedReadSource,AttackToolBinding&'
    })
    if ($bound.Count -ne 1 -or $bound[0].Parameters[2].Name -cne 'usedBinding') {
        throw 'Recheck GetBoundAttackTool and the binding fallback'
    }
    Test-CallSequence (Get-GameMethod SurfaceWaterRegion DoTriggerEnterFinishedEnterScene) 'Gameplay::get_SpellCrest\(\)\ncallvirt System.Boolean ToolBase::get_IsEquipped\(\)'
    Test-CallSequence (Get-GameMethod TransitionPoint TryDoTransition) 'callvirt System.Boolean HeroController::IsShamanCrestEquipped\(\)'
    Test-CallSequence (Get-GameMethod HealthManager TakeDamage) 'ldfld System.String PlayerData::CurrentCrestID\nldstr Reaper\ncall System.Boolean System.String::op_Equality'
    Test-CallSequence (Get-GameMethod HeroController SetConfigGroup) 'ldstr HC CONFIG UPDATED\nldc.i4.0 \ncall System.Void FSMUtility::SendEventToGameObject'
    $eva = Get-GameMethod HutongGames.PlayMaker.Actions.CountCrestUnlockPoints OnEnter
    Test-CallSequence $eva 'callvirt System.Boolean ToolCrest::get_IsHidden\(\)\nbrtrue'
    $evaPatch = $mod.GetType('RandomCrestMod.CrestUpgraderPatches')
    $hooks = $evaPatch.Methods.CustomAttributes.AttributeType.Name
    if ($hooks -notcontains 'HarmonyTranspiler' -or $hooks -contains 'HarmonyPostfix') {
        throw 'Eva must skip Chaos during counting without subtracting points afterwards'
    }
    $language = $modules['TeamCherry.Localization'].GetType('TeamCherry.Localization.Language')
    $switch = $language.Methods.Where({ $_.Name -ceq 'DoSwitch' })[0]
    $anchors = $switch.Body.Instructions.Where({
        $_.OpCode.Code -eq 'Ldtoken' -and $_.Operand.FullName -eq 'TeamCherry.Localization.LocalizedAsset'
    })
    if ($anchors.Count -ne 1) { throw 'Review the asset refresh anchor in Language.DoSwitch' }
    Test-CallSequence $switch '(?s)stsfld [^\n]+::_currentEntrySheets.*ldtoken TeamCherry.Localization.LocalizedAsset\n.*::LocalizeAsset\(\).*ldstr ChangedLanguage'
    if (!$mod.GetType('RandomCrestMod.LocalisationPatches')) { throw 'Missing localisation hooks' }
    if ($Portable) {
        # The public reference pack predates the DLC. The CI build resolves these by name.
        $names = $mod.Types.Methods.Body.Instructions.Where({ $_.OpCode.Code -eq 'Ldstr' }).Operand
        foreach ($name in 'SeafarerV1Crest','lineCasterActive','isHarpoonDashing','SeafarerTearConsumePip','ToolLiquidsOverride') {
            if ($names -cnotcontains $name) { throw "Check portable DLC lookup $name" }
        }
    } else {
        $references = $mod.GetMemberReferences().FullName
        foreach ($member in 'Gameplay::get_SeafarerV1Crest','HeroControllerStates::lineCasterActive',
            'HeroControllerStates::isHarpoonDashing','CollectableUIMsg::Spawn\(ICollectableUIMsgItem,UIMsgPopupBaseBase,System.Boolean\)') {
            if (!($references -match $member)) { throw "Check local DLC build reference $member" }
        }
    }
    Write-Output "Passed $count attributed hooks, tool binding overload, six IL patterns and DLC build checks."
}
finally {
    foreach ($module in $modules.Values) { $module.Dispose() }
    if ($mod) { $mod.Dispose() }
}
