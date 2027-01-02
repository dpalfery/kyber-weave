#!/usr/bin/env python3
import json
import sys


APPROVED_MODELS = {
    "composer-2.5",
    "grok-4.7-low",
    "grok-4.7-medium",
    "grok-4.7-high",
    "grok-4.7-xhigh",
}


def main():
    try:
        event = json.load(sys.stdin)
    except (ValueError, RecursionError):
        event = None

    model = event.get("subagent_model") if isinstance(event, dict) else None
    if isinstance(model, str) and model in APPROVED_MODELS:
        print(json.dumps({"permission": "allow"}))
        return

    print(json.dumps({
        "permission": "deny",
        "user_message": "Kyber-Weave only allows standard Grok 4.7 and Composer 2.5 subagents. Select an approved model explicitly; do not retry with a fallback.",
    }))


if __name__ == "__main__":
    main()
