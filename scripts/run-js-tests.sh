#!/bin/bash

# BlazorBlueprint JS Test Runner
# Runs the pure-logic JS test suite under tests/js via Node's built-in test runner.
# Zero dependencies, no build step. DOM behavior is covered by the demo hosts /
# Playwright evidence, not by this suite (see PLAN-JS-0-RTT.md §0.1).

shopt -s globstar nullglob

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
JS_TEST_DIR="$PROJECT_ROOT/tests/js"

if [ ! -d "$JS_TEST_DIR" ]; then
    echo "Error: JS test directory not found at $JS_TEST_DIR"
    exit 1
fi

echo ""
echo "BlazorBlueprint JS Test Runner"
echo "==============================="
echo ""

node --test "$JS_TEST_DIR"/**/*.test.mjs
