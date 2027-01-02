"""Promoted release boundaries and unchanged runtime, not live acceptance.

The live sizing/status correction intentionally supersedes
historical pixel equality. public-ui-contract-test.py and compiled renders cover
its UI; the original recommendation ledger, branding and transport stay frozen.
"""
from pathlib import Path
import subprocess
r=Path(__file__).resolve().parents[1]
base='414c1db3c4d921f9d667ad1afc976c217332456a'
def old(p):return subprocess.check_output(['git','show',base+':'+p],cwd=r).decode().replace('\r\n','\n')
assert (r/'docs/public-ui-polish.md').read_text(encoding='utf-8')==old('docs/public-ui-polish.md')
runtime_base='54492975c7b6ff2f90f3745bcf6bcde12365fbee'
cs=(r/'GillionsGameSync.csproj').read_text()
assert '<Version>1.0.31.28</Version>' in cs and 'GILLIONS_PUBLIC_BUILD' in cs
assert 'https://xivpf.com/contribute/multiple' not in cs
# Market (#1615): only an answer from Gillions itself stops sharing. Exactly these places; MarketTests covers them.
market_changes=[
 ('    private readonly PassingRefusal passing = new();\n', ''),
 ('                    passing.Ended();\n', ''),
 (' || passing.Holds(session!.AuthorizationKey, now)) return;', ') return;'),
 ('                if (ContributionAnswer.Passing(response.StatusCode, refusal)) lock (gate) passing.Refused(captured.AuthorizationKey, utcNow(), delay);\n', ''),
 ('            var refusal = ContributionAnswer.MayRefuse(response.StatusCode) ? await ContributionAnswer.ReadRefusalAsync(response.Content) : [];\n            if (ContributionAnswer.Refused(response.StatusCode, refusal)) {\n',
  '            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) {\n'),
 ('// Persist enrollment stop, also after a logout or Off since.','// Persist enrollment stop before reading any response.'),
 ('    // For the window only: Gillions said that it has no such address.\n    internal bool EndpointStopped { get { lock (gate) return endpointStopped; } }\n',
  ''),
 ('status = "Gillions has no Market address for this plugin; stopped until the plugin is reloaded.";',
  'status = "Market endpoint unavailable/redirected; stopped for this load. Site must establish the contract.";'),
 ('                return;\n            }\n            // Besides a 401 or 403, only these two need their content; reading it must not cost any other answer its own meaning.\n            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed)\n                refusal = await ReadBounded(response.Content, deadline.Token);\n            if (ContributionAnswer.UnknownAddress(response.StatusCode, refusal)) {\n                lock (gate) if (session is null || session.AuthorizationKey == captured.AuthorizationKey) { endpointStopped = true; pending.Clear(); }\n                outcome = "Gillions has no Market address for this plugin; stopped until the plugin is reloaded. No alternate receiver.";\n            } else {\n                retry = ContributionAnswer.Temporary(response.StatusCode, refusal);\n',
  '            } else if ((int)response.StatusCode is >= 300 and < 400 || response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed) {\n                lock (gate) if (session is null || session.AuthorizationKey == captured.AuthorizationKey) { endpointStopped = true; pending.Clear(); }\n                outcome = "Market endpoint unavailable/redirected; stopped for this load. No alternate receiver.";\n            } else {\n                retry = response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable or HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout;\n'),
]
for p in ['FateTransport.cs','FateDiscovery.cs','PersonalSync.cs','TravelSync.cs','MarketContributionCore.cs','PartyFinderLinkRequests.cs']:
 text=next((r / 'src').rglob(p), r / p).read_text()
 previous=subprocess.check_output(['git','show',runtime_base+':'+p],cwd=r).decode().replace('\r\n','\n')
 text=text.replace('SiteClock.UtcNow','DateTime.UtcNow') # #1967: one clock on Gillions' time, otherwise as before.
 if p=='MarketContributionCore.cs':
  for changed,original in market_changes:
   assert text.count(changed)==1,changed
   text=text.replace(changed,original)
 # These three wire fixes have focused behavior tests. Keep the rest frozen.
 contract_changes={
  'FateTransport.cs': ('    };\n', '    internal static int RetrySeconds', '    internal static FateSendDisposition Response'),
  'PersonalSync.cs': ('    internal static bool HuntCoverageFresh', '    internal static bool PayloadValid', None),
  'TravelSync.cs': ('        Binding = binding; ObservedAtUtc = observation.ObservedAtUtc;\n', '        Nonce = ', None),
 }
 if p in contract_changes:
  start,end,old_start=contract_changes[p]
  if p=='FateTransport.cs':
   start='    // The body is immutable UTF-8'
  def outside_change(source, marker):
   left, rest=source.split(marker,1)
   return left+end+rest.split(end,1)[1]
  assert outside_change(text,start)==outside_change(previous,old_start or start),p
 else:
  assert text==previous,p
 assert 'NativeProduct.Name' in text,p
 assert '"GillionsGameSyncTest"' not in text,p
# 0.0.129.4 (W17): an appearance snapshot names the compiled product; Stable 1.0.31.23 sent the Testing name.
appearance=(r/'src/Collections/CharacterAppearance.cs').read_text()
assert 'public string CollectorProduct => NativeProduct.Name;' in appearance and '"GillionsGameSyncTest"' not in appearance
for p in ['BeastmasterLocalView.cs','DashboardLocalView.cs']:
 assert next((r / 'src').rglob(p), r / p).read_text().startswith('#if GILLIONS_TEST_BUILD\n'),p
for p in ['FateLocalView.cs','TravelContextLocalView.cs','SubmarineLocalView.cs']:
 text=next((r / 'src').rglob(p), r / p).read_text()
 assert '#if GILLIONS_TEST_BUILD\n    private void Draw' in text or '#if GILLIONS_TEST_BUILD\n    internal string Diagnostic' in text or '#if GILLIONS_TEST_BUILD\n    private void Change' in text,p
assert subprocess.check_output(['git','show',base+':assets/GillionsGameSync-icon-v4.png'],cwd=r)==(r/'assets/GillionsGameSync-icon-v4.png').read_bytes()
print('Public source checks PASS: historical ledger/icon and accepted transport unchanged; explicit channel identity; diagnostic renderers excluded. UI corrections validated separately, not live acceptance.')
