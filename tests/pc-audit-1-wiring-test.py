"""PC audit 1 (2026-12-24, handoffs/plugin/pc-audit-1-20261224/AUDIT-1.md), findings 1, 2 and 3, where Plugin.cs uses them.
The same file on Stable 1.0.31.25 and Testing 0.0.129.8 (finding 5 is Testing's, in pc-audit-5-chat-test.py).
Source only: no network, game state or build. PcReview123Tests covers the window's line; ItemLinkPollTests runs
the real link poll for finding 3; testing-distribution-contract-test.py pins the pairing kept until a new code is accepted.
  1. Automatic sync that the plugin turned off for a blocked account (the only place it is turned off, always with the block
     code) comes back on when Gillions accepts a sync or a new pairing, but only if it was on at the first block (PC review 12-24
     finding 2: the block records it; a block an older plugin saved has no record and stays off); a saved "off" without the code
     is shown with a button,
     and a member's own "off" keeps its documented meaning (docs/privacy.md: recurring collection is off, so the line says that Gil
     changes and venture results aren't recorded).
  2. A pairing attempt changes nothing saved but the cleared code until Gillions accepts it.
  3. Sync now and a returning connection end a link poll paused by a refusal from Gillions.
Every check has a mutant below that must make it fail on that check.
"""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
NAMES = ('Plugin.cs', 'PluginPublicUi.cs', 'PluginSyncReliability.cs', 'PluginWindowModel.cs')


def between(text, start, end):
    """The text from start to the first end after it; '' if start is missing (a check then fails, it never raises)."""
    at = text.find(start)
    if at < 0:
        return ''
    stop = text.find(end, at + len(start))
    return text[at:stop if stop >= 0 else len(text)]


RECORDED = ('Observe("Retainer ventures", now,', 'Observe("Gil ledger", now,', 'Observe("Retainer listings", now,')
PRESENCE = '        if (!presenceInFlight && now >= nextRetainerPresenceUtc)\n'
OFF_TEXT = 'public const string AutomaticOff = "Automatic sync is off, so Gil changes and venture results aren\'t recorded. You can still sync manually, or turn it back on.";'
LEDGER = '        if (disposed || !framework.IsInFrameworkUpdateThread || !clientState.IsLoggedIn || !configuration.AutomaticSync || !HasPairedSession) return false;\n'
TURNED_OFF = ('                    if (string.IsNullOrEmpty(configuration.SyncBlockedCode)) configuration.SyncBlockedAutomaticWasOn = configuration.AutomaticSync;\n'
              '                    configuration.AutomaticSync = false; configuration.SyncBlockedCode = rejection.Code;')
SYNC_BACK_ON = ('                if (submitted > 0 && !string.IsNullOrEmpty(configuration.SyncBlockedCode)) {\n'
                '                    // PC audit 12-24 finding 1: an accepted sync ends the block; automatic sync comes back on only if the block turned\n'
                '                    // it off (PC review 12-24 finding 2: a member\'s own "off", or a block an older plugin saved without a record, stays\n'
                '                    // off, and the window offers the switch).\n'
                '                    if (configuration.SyncBlockedAutomaticWasOn) configuration.AutomaticSync = true;\n'
                '                    configuration.SyncBlockedCode = ""; configuration.SyncBlockedMessage = ""; configuration.SyncBlockedAutomaticWasOn = false; RequestConfigurationSave();\n'
                '                }\n')
PAIR_BACK_ON = ('                if (!string.IsNullOrEmpty(configuration.SyncBlockedCode) && configuration.SyncBlockedAutomaticWasOn) configuration.AutomaticSync = true;\n'
                '                configuration.SyncBlockedCode = ""; configuration.SyncBlockedMessage = ""; configuration.SyncBlockedAutomaticWasOn = false;\n')
RECORD = 'public bool SyncBlockedAutomaticWasOn { get; set; }\n'
BUTTON = ('PluginWindowModel.AutomaticOff => new("Automatic sync is off.",full,1,"Turn on automatic sync",'
          '() => QueueUiAction(() => { configuration.AutomaticSync = true; RequestConfigurationSave(); }),null),')
ACTIVE_AGAIN = ('_ when full.StartsWith("Your Gillions trial has ended",StringComparison.Ordinal) => new("Your Gillions trial has ended. Check your account on Gillions. "+PluginWindowModel.ActiveAgainPressSync,full,2,',
           '_ when full.StartsWith("This Gillions account is disabled",StringComparison.Ordinal) => new("This Gillions account is disabled. Check it on Gillions. "+PluginWindowModel.ActiveAgainPressSync,full,2,')
ACTIVE_AGAIN_TEXT = 'public const string ActiveAgainPressSync = "Account active again? Press Sync now.";'
OFF_LINE = 'if (paired && !automatic && string.IsNullOrEmpty(blockedCode)) warnings.Add(AutomaticOff);'
PAIR_START = ('                pairingInFlight = true;\n                ownsPairAttempt = true;\n                pairingFailureMessage = "";\n')
PAIR_SAVE = ('                var pairingCode = configuration.PairingCode; configuration.PairingCode = "";\n'
             '                RequestConfigurationSave();\n'
             '                return requestLifetime.Capture(SyncRequestMode.Pair, activeRetainerCharacterContentId, null, origin, pairingCode);\n')
REFUSAL_CLEAR = ('        else if (itemLinkRefusalPause) { BackoffItemLinkPoll(TimeSpan.Zero); skipped.Add(SyncCategory.ItemLink); }\n'
                 '        itemLinkRefusalPause = false;\n')
REFUSAL_SET = 'await CommitAsync(permit, _ => { BackoffItemLinkPoll(pause); itemLinkRefusalPause = true; });'


def check(files):
    """Returns the names of the failed checks."""
    plugin, ui, reliability, model = (files[name] for name in NAMES)
    failed = []

    def need(ok, name):
        if not ok:
            failed.append(name)

    need(plugin.count('configuration.AutomaticSync = false') == 1 and TURNED_OFF in plugin,
         'A1 the plugin turns automatic sync off in one place, always with the block code')
    need(plugin.count('configuration.SyncBlockedAutomaticWasOn = configuration.AutomaticSync;') == 1 and plugin.count(RECORD) == 1
         and plugin.count('configuration.SyncBlockedAutomaticWasOn = false;') == 2 and plugin.count('SyncBlockedAutomaticWasOn') == 6,
         'R1 the first block records whether automatic sync was on; only an ended block clears the record, and nothing else sets it')
    need(all(line in ui for line in ACTIVE_AGAIN) and ACTIVE_AGAIN_TEXT in model and model.count('" + ActiveAgainPressSync);') == 2,
         'R2 both block lines, short and full, say "Account active again? Press Sync now."')
    need(SYNC_BACK_ON in between(plugin, 'failureStage = "final_commit";', 'var notReady = WithheldResources(withheld);'),
         'A2 an accepted sync after a block turns automatic sync back on and clears the code')
    pair = between(plugin, 'private async Task PairAsync() {', '\n    private async Task DisconnectAsync()')
    need(PAIR_BACK_ON in between(pair, 'var session = PairedSession.Create(', '} catch (Exception error) {'),
         'A3 an accepted pairing turns automatic sync back on only when the plugin had turned it off')
    need(OFF_LINE in model and BUTTON in ui and plugin.count('configuration.AutomaticSync = true') == 2,
         'A4 a saved "off" without the block code is shown, with the one button that turns it on')
    start = between(pair, 'permit = await framework.RunOnFrameworkThread(() => {', '            });\n')
    # The only configuration it touches: the code read and cleared (3), and the server address read (1).
    need(PAIR_START in start and PAIR_SAVE in start and start.index(PAIR_START) < start.index(PAIR_SAVE) and start.count('configuration.') == 4,
         'P1 a pairing attempt saves only the cleared code until Gillions accepts the new one')
    need(REFUSAL_CLEAR in between(reliability, 'private SyncCategory[] ClearTransportWaits() {', '\n    }\n') and plugin.count(REFUSAL_SET) == 1,
         'L1 Sync now and a returning connection end a link poll paused by a refusal from Gillions')
    tick = between(plugin, 'private void UpdateOwnedState() {', '\n    }\n')
    gate = '        if (!configuration.AutomaticSync) return;\n'
    at = tick.find(gate)
    need(tick.count(gate) == 1 and all(tick.find(capture) > at for capture in RECORDED) and PRESENCE in tick and tick.find(PRESENCE) > at,
         'A5 a member\'s own "off" still means no recurring collection: presence, Gil, ventures and listings wait behind it')
    ledger = between(plugin, 'private bool CanCaptureLedgerEvidence() {', '\n    }\n')
    need(LEDGER in ledger and plugin.count('CanCaptureLedgerEvidence()') == 3 and OFF_TEXT in model,
         'A6 Gil and retainer sale records from chat also stop with it off, and the window\'s line says so')
    return failed


def main():
    files = {name: next((ROOT / 'src').rglob(name), ROOT / name).read_text(encoding='utf-8').replace('\r\n', '\n') for name in NAMES}
    failed = check(files)
    if failed:
        raise SystemExit('PC audit 1 wiring FAILED: ' + '; '.join(failed))
    # label: (file, old, new, the check that must fail)
    mutants = {
        'a second place turns it off': ('Plugin.cs', 'configuration.SyncBlockedAutomaticWasOn = false;\n                RefreshSessionContext();',
                                        'configuration.SyncBlockedAutomaticWasOn = false; configuration.AutomaticSync = false;\n                RefreshSessionContext();', 'A1'),
        'off without the code': ('Plugin.cs', TURNED_OFF, 'configuration.AutomaticSync = false; configuration.SyncBlockedCode = "";', 'A1'),
        'a sync leaves it off': ('Plugin.cs', '                    if (configuration.SyncBlockedAutomaticWasOn) configuration.AutomaticSync = true;\n', '', 'A2'),
        'any sync turns it on': ('Plugin.cs', '                if (submitted > 0 && !string.IsNullOrEmpty(configuration.SyncBlockedCode)) {\n                    // PC audit',
                                 '                if (true) {\n                    // PC audit', 'A2'),
        'pairing leaves it off': ('Plugin.cs', '                if (!string.IsNullOrEmpty(configuration.SyncBlockedCode) && configuration.SyncBlockedAutomaticWasOn) configuration.AutomaticSync = true;\n', '', 'A3'),
        'pairing undoes a member off': ('Plugin.cs', 'if (!string.IsNullOrEmpty(configuration.SyncBlockedCode) && configuration.SyncBlockedAutomaticWasOn) configuration.AutomaticSync = true;', 'configuration.AutomaticSync = true;', 'A3'),
        'pairing ignores the record': ('Plugin.cs', 'if (!string.IsNullOrEmpty(configuration.SyncBlockedCode) && configuration.SyncBlockedAutomaticWasOn) configuration.AutomaticSync = true;', 'if (!string.IsNullOrEmpty(configuration.SyncBlockedCode)) configuration.AutomaticSync = true;', 'A3'),
        'sync ignores the record': ('Plugin.cs', '                    if (configuration.SyncBlockedAutomaticWasOn) configuration.AutomaticSync = true;\n', '                    configuration.AutomaticSync = true;\n', 'A2'),
        'a second block overwrites the record': ('Plugin.cs', '                    if (string.IsNullOrEmpty(configuration.SyncBlockedCode)) configuration.SyncBlockedAutomaticWasOn = configuration.AutomaticSync;\n', '                    configuration.SyncBlockedAutomaticWasOn = configuration.AutomaticSync;\n', 'A1'),
        'block records nothing': ('Plugin.cs', '                    if (string.IsNullOrEmpty(configuration.SyncBlockedCode)) configuration.SyncBlockedAutomaticWasOn = configuration.AutomaticSync;\n', '', 'A1'),
        'record kept after a sync': ('Plugin.cs', 'configuration.SyncBlockedMessage = ""; configuration.SyncBlockedAutomaticWasOn = false; RequestConfigurationSave();', 'configuration.SyncBlockedMessage = ""; RequestConfigurationSave();', 'A2'),
        'record kept after a pairing': ('Plugin.cs', 'configuration.SyncBlockedMessage = ""; configuration.SyncBlockedAutomaticWasOn = false;\n                RefreshSessionContext();', 'configuration.SyncBlockedMessage = "";\n                RefreshSessionContext();', 'A3'),
        'record set somewhere else': ('Plugin.cs', '                configuration.SyncBlockedCode = ""; configuration.SyncBlockedMessage = ""; configuration.SyncBlockedAutomaticWasOn = false;\n', '                configuration.SyncBlockedCode = ""; configuration.SyncBlockedMessage = ""; configuration.SyncBlockedAutomaticWasOn = false; configuration.SyncBlockedAutomaticWasOn = true;\n', 'R1'),
        'short trial line without it': ('PluginPublicUi.cs', 'Check your account on Gillions. "+PluginWindowModel.ActiveAgainPressSync', 'Check your account on Gillions."', 'R2'),
        'short disabled line without it': ('PluginPublicUi.cs', 'Check it on Gillions. "+PluginWindowModel.ActiveAgainPressSync', 'Check it on Gillions."', 'R2'),
        'full lines without it': ('PluginWindowModel.cs', 'on the website. " + ActiveAgainPressSync);\n        if (blockedCode == "ACCOUNT_DISABLED")', 'on the website.");\n        if (blockedCode == "ACCOUNT_DISABLED")', 'R2'),
        'other words': ('PluginWindowModel.cs', ACTIVE_AGAIN_TEXT, 'public const string ActiveAgainPressSync = "Sync comes back by itself.";', 'R2'),
        'record not saved': ('Plugin.cs', RECORD, 'public bool SyncBlockedAutomaticWasOn { get; private set; }\n', 'R1'),
        'off never shown': ('PluginWindowModel.cs', OFF_LINE, '', 'A4'),
        'off shown during a block': ('PluginWindowModel.cs', '!automatic && string.IsNullOrEmpty(blockedCode)', '!automatic', 'A4'),
        'button does nothing': ('PluginPublicUi.cs', '{ configuration.AutomaticSync = true; RequestConfigurationSave(); }', '{ RequestConfigurationSave(); }', 'A4'),
        'pairing drops the old one': ('Plugin.cs', '                var pairingCode = configuration.PairingCode; configuration.PairingCode = "";\n                RequestConfigurationSave();',
                                      '                configuration.PairingRequired = true;\n                var pairingCode = configuration.PairingCode; configuration.PairingCode = "";\n                RequestConfigurationSave();', 'P1'),
        'pairing resets the session first': ('Plugin.cs', '                var pairingCode = configuration.PairingCode; configuration.PairingCode = "";\n                RequestConfigurationSave();',
                                             '                var pairingCode = configuration.PairingCode; configuration.PairingCode = "";\n                ResetSessionContext(); RequestConfigurationSave();', 'P1'),
        'code kept on disk': ('Plugin.cs', '                var pairingCode = configuration.PairingCode; configuration.PairingCode = "";\n                RequestConfigurationSave();\n',
                              '                var pairingCode = configuration.PairingCode; configuration.PairingCode = "";\n', 'P1'),
        'refusal pause never ends': ('PluginSyncReliability.cs', '        else if (itemLinkRefusalPause) { BackoffItemLinkPoll(TimeSpan.Zero); skipped.Add(SyncCategory.ItemLink); }\n', '', 'L1'),
        'refusal never marked': ('Plugin.cs', REFUSAL_SET, 'await CommitAsync(permit, _ => BackoffItemLinkPoll(pause));', 'L1'),
        'recorded while off': ('Plugin.cs', '        if (!configuration.AutomaticSync) return;\n        if (!presenceInFlight && now >= nextRetainerPresenceUtc)\n',
                               '        if (!presenceInFlight && now >= nextRetainerPresenceUtc)\n', 'A5'),
        'listings read while off': ('Plugin.cs', '        if (!configuration.AutomaticSync) return;\n        if (!presenceInFlight && now >= nextRetainerPresenceUtc)\n',
                                    '        if (!presenceInFlight && now >= nextRetainerPresenceUtc)\n        if (!configuration.AutomaticSync) return;\n', 'A5'),
        'ledger recorded while off': ('Plugin.cs', LEDGER, '        if (disposed || !framework.IsInFrameworkUpdateThread || !clientState.IsLoggedIn || !HasPairedSession) return false;\n', 'A6'),
        'line hides what off costs': ('PluginWindowModel.cs', "so Gil changes and venture results aren't recorded. ", '', 'A6'),
    }
    for label, (name, old, new, expect) in mutants.items():
        if files[name].count(old) != 1:
            raise SystemExit(f'PC audit 1 wiring: mutant "{label}" does not apply (its text is not in {name} exactly once)')
        hit = check(dict(files, **{name: files[name].replace(old, new)}))
        if not any(line.startswith(expect + ' ') for line in hit):
            raise SystemExit(f'PC audit 1 wiring: mutant "{label}" survived {expect} (failed: {hit})')
    print(f'PC audit 1 wiring PASS: 10 checks; {len(mutants)} mutants caught, each on its named check.')


if __name__ == '__main__':
    main()
