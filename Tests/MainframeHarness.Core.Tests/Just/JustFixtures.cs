namespace MainframeHarness.Core.Tests.Just;

internal static class JustFixtures
{
    /// <summary>`just --dump --dump-format json` of the engine justfile, trimmed to a few recipes plus two private ones.</summary>
    public const string Dump = """
{
 "recipes": {
  "build": {
   "attributes": [],
   "body": [],
   "dependencies": [],
   "doc": "Build the solution (0 warnings enforced: warnings are errors)",
   "name": "build",
   "parameters": [
    {
     "default": "Debug",
     "export": false,
     "flag": false,
     "help": null,
     "kind": "singular",
     "long": null,
     "max": null,
     "min": null,
     "multiple": false,
     "name": "config",
     "pattern": null,
     "short": null,
     "value": null
    }
   ],
   "priors": 0,
   "private": false,
   "quiet": false,
   "namepath": "build",
   "shebang": false
  },
  "bench": {
   "attributes": [],
   "body": [],
   "dependencies": [],
   "doc": "Run benchmarks and compare with baseline.json (fails on >10% slower or more allocation)",
   "name": "bench",
   "parameters": [
    {
     "default": "*",
     "export": false,
     "flag": false,
     "help": null,
     "kind": "singular",
     "long": null,
     "max": null,
     "min": null,
     "multiple": false,
     "name": "filter",
     "pattern": null,
     "short": null,
     "value": null
    }
   ],
   "priors": 0,
   "private": false,
   "quiet": false,
   "namepath": "bench",
   "shebang": false
  },
  "golden-update": {
   "attributes": [],
   "body": [],
   "dependencies": [],
   "doc": "Re-record the golden images for this machine's driver (moltenvk, lavapipe, ...); review before committing",
   "name": "golden-update",
   "parameters": [
    {
     "default": "1",
     "export": true,
     "flag": false,
     "help": null,
     "kind": "singular",
     "long": null,
     "max": null,
     "min": null,
     "multiple": false,
     "name": "UPDATE_GOLDENS",
     "pattern": null,
     "short": null,
     "value": null
    }
   ],
   "priors": 0,
   "private": false,
   "quiet": false,
   "namepath": "golden-update",
   "shebang": false
  },
  "_hidden": {
   "name": "_hidden",
   "doc": null,
   "parameters": [],
   "private": false,
   "body": []
  },
  "secret": {
   "name": "secret",
   "doc": "x",
   "parameters": [],
   "private": true,
   "body": []
  },
  "nodoc": {
   "name": "nodoc",
   "doc": null,
   "parameters": [
    {
     "name": "a"
    },
    {
     "name": "b"
    }
   ],
   "private": false,
   "body": []
  }
 }
}
""";
}
