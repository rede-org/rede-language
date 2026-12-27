# Rede Execution Semantics

What a Rede program does when it runs. [Grammar.md](Grammar.md) defines how programs are written, [Glossary.md](Glossary.md) defines the words, and the [feature map](../Features/FeatureMap.html) describes how each part is built.

**Every target runtime must behave as these rules say.** "Must", "may" and "never" are meant exactly. Two runtimes may differ only where a rule says that something is unspecified or left to the runtime.

## Rules at a glance

| Rule | In one line |
|---|---|
| [S-MODEL-1](#s-model-1) | Contexts are state and can be evaluated. Records are plain data and can't. |
| [S-STATE-1](#s-state-1) | Every data value has a default. There is no null. |
| [S-INIT-1](#s-init-1) | Operations qualified `when initialized` occur once, at startup. |
| [S-EVAL-1](#s-eval-1) | `evaluate` performs every operation the context qualifies, and waits for them. |
| [S-EVAL-2](#s-eval-2) | Contexts evaluated together qualify operations that require exactly those contexts. |
| [S-AS-1](#s-as-1) | `value as Context` creates a new instance with that primary value. |
| [S-INPUT-1](#s-input-1) | An operation's input contexts are the contexts that were evaluated, not copies. |
| [S-CAP-1](#s-cap-1) | A capability's operation without logic is performed by a binding. |
| [S-ORD-1](#s-ord-1) | The order of qualifying operations is unspecified, but the same on every run. |
| [S-CONC-1](#s-conc-1) | One operation runs at a time. |
| [S-TERM-1](#s-term-1) | A runtime may limit how deep evaluations nest, and must fail clearly at the limit. |
| [S-ERR-1](#s-err-1) | A missing or failing binding stops the program with a clear error. |

## Reading a rule

- **Rule** is the requirement. **Example** shows it, and **Details** cover the edges.
- **Analyzer** is what `rede-lang` checks or records, so that a runtime doesn't have to.
- **Not decided** is what the rule leaves open. A program can't depend on it, and a runtime shouldn't invent an answer that programs could notice.
- **Feature** links to the feature map, and **Grammar** to the syntax the rule gives meaning to.
- IDs are `S-<AREA>-<n>` and are never reused. A withdrawn rule stays, marked *Removed*.

---

## State

### S-MODEL-1

**Contexts and records**

- **Rule:** A context holds state: only contexts can be evaluated, and only contexts can be what an operation requires. A record is organized data used inside contexts, and is never evaluated. A context is never part of another context or of a record.
- **Example:** With `Point :: Num, Num : record x, y.` and `Segment :: from one Point to another Point : context start, finish.`, a `Segment` holds two points. Only the `Segment` can be evaluated.
- **Details:** A record inside a context is part of that context's state, not a unit of state of its own.
- **Why:** If contexts could nest, the language would have to say whether an outer context reacts when an inner one changes, and whether evaluating one evaluates the other. Records give structure without those questions.
- **Analyzer:** Rejects a context used as data (`RL2003`), a record as a parameter (`RL2009`), and evaluating anything but a context (`RL2012`).
- **Not decided:** How a context changes after it is created, how long it lives, and what reacts to a change.
- **Feature:** [L001](../Features/FeatureMap.html#L001) · **Grammar:** [G-DATA-1](Grammar.md#g-data-1), [G-DATA-2](Grammar.md#g-data-2) · **Since:** 0.1

### S-STATE-1

**Every data value has a default**

- **Rule:** A new instance starts with every data value at its default: the stand-in if one is written, and otherwise the default of its type. `Num` defaults to `0` and `String` to `""`. A record defaults to an instance with all of its own values at their defaults. There is no null.
- **Example:** With `Position :: Num, Num : context x[-1], y.`, a new `Position` has `x` at `-1` and `y` at `0`.
- **Details:** Records can't contain themselves, so working out a default always ends.
- **Analyzer:** Records each field's default in the IR. A field without one there takes its record type's default. Rejects a stand-in that doesn't suit the type (`RL2006`).
- **Not decided:** Whether a type for "possibly no value" will exist.
- **Feature:** [L001](../Features/FeatureMap.html#L001) · **Grammar:** [G-DATA-3](Grammar.md#g-data-3), [G-DATA-4](Grammar.md#g-data-4) · **Since:** 0.1

---

## Causing operations

### S-INIT-1

**`when initialized`: operations at startup**

- **Rule:** When the application starts, every operation qualified `when initialized` occurs once. The program ends when they, and everything they caused, have finished.
- **Example:** `Output Hello World :: operation when initialized? evaluate "Hello World!" as Console Message.` occurs once, at startup.
- **Details:** Several operations can be qualified this way, and their order follows [S-ORD-1](#s-ord-1). Repeating `when initialized` on one operation doesn't make it occur twice. A program without any does nothing.
- **Analyzer:** Records the qualification. Rejects one on an operation with parameters (`RL2013`), since nothing can supply contexts at startup yet.
- **Not decided:** Startup contexts are planned as [L009](../Features/FeatureMap.html#L009). An operation will then occur only if the application was started with the contexts it requires.
- **Feature:** [L002](../Features/FeatureMap.html#L002) · **Grammar:** [G-OP-3](Grammar.md#g-op-3) · **Since:** 0.1

### S-EVAL-1

**Evaluating a context**

- **Rule:** `evaluate` performs every operation that the evaluated context qualifies, each once, and waits until all of them have finished. An operation qualifies when it requires exactly one context, of the evaluated context's type, and its qualifications hold. If none qualifies, nothing happens, and that isn't an error.
- **Example:** `evaluate "Hello World!" as Console Message` performs `Write Console Message : operation <message>`, and only then does the evaluating operation continue.
- **Details:** What a performed operation evaluates is waited for in the same way, however deep it goes. `when initialized` holds only at startup, so an operation qualified by it never occurs because of an `evaluate`.
- **Why:** An operation says what it applies to and when. Adding one never means changing the code that causes it to occur.
- **Analyzer:** Records what each operation requires and what each `evaluate` evaluates.
- **Not decided:** An `evaluate` that doesn't wait (the book's `\evaluate`), and one that depends on whether another performed anything (`or`, `and`).
- **Feature:** [L003](../Features/FeatureMap.html#L003) · **Grammar:** [G-EVAL-1](Grammar.md#g-eval-1), [G-OP-2](Grammar.md#g-op-2) · **Since:** 0.1

### S-EVAL-2

**Evaluating several contexts together**

- **Rule:** `evaluate <a, b>` performs every operation that requires exactly the evaluated contexts: the same types, and as many of each. The order in the brackets doesn't affect which operations qualify. When several contexts have the same type, they go to that type's parameters in the order written. Everything else is as in [S-EVAL-1](#s-eval-1).
- **Example:** `evaluate <"Welcome!" as Console Message, "Ada" as Visitor>` performs `Greet Visitor :: greets a Visitor with a Console Message : operation <visitor, greeting>`.
- **Details:** An operation that requires only some of the contexts doesn't occur, and neither does one that requires more. All of the contexts are created, in the order written, before any operation occurs. `evaluate <a>` means the same as `evaluate a`.
- **Analyzer:** Records the contexts in the order written (IR kind `operable`). Rejects a value that isn't a context (`RL2012`).
- **Feature:** [L007](../Features/FeatureMap.html#L007) · **Grammar:** [G-VAL-3](Grammar.md#g-val-3), [G-OP-2](Grammar.md#g-op-2) · **Since:** 0.1

### S-AS-1

**`as`: a value as a context**

- **Rule:** `value as Context` creates a new instance of the context. Its primary value is the value, and its other data are at their defaults ([S-STATE-1](#s-state-1)). The instance exists before the statement that uses it acts on it.
- **Example:** `"Hello World!" as Console Message` is a `Console Message` whose primary value is `Hello World!`.
- **Details:** Each time it runs, `as` creates another instance, even for the same value.
- **Analyzer:** Rejects an unknown name (`RL2008`), something other than a context (`RL2009`), a context without a primary value (`RL2010`), and a value that doesn't suit it (`RL2011`).
- **Not decided:** How long the instance lives after the statement and everything it caused.
- **Feature:** [L003](../Features/FeatureMap.html#L003) · **Grammar:** [G-VAL-2](Grammar.md#g-val-2) · **Since:** 0.1

### S-INPUT-1

**An operation's input contexts**

- **Rule:** When an operation occurs, each of its parameters names the context it was given ([S-EVAL-1](#s-eval-1), [S-EVAL-2](#s-eval-2)). Using that name in the operation's logic gives that same instance, never a copy or a new one. It stays available until the operation has finished.
- **Example:** `Say Together :: Console Message with Console Message : operation <a, b>? evaluate a, evaluate b.` occurs when two messages are evaluated together. It evaluates the first alone, waits for everything that causes, and then evaluates the second alone.
- **Details:** An input can be used any number of times, or not at all. Evaluating it follows the same rules as evaluating any context, so an operation that requires only a `Console Message` and evaluates it causes itself, without end ([S-TERM-1](#s-term-1)). In `evaluate <a, a>`, the one instance counts as two contexts, and both parameters are given it.
- **Why:** Other operations have to see the context that was evaluated, and not one that only looks like it. The difference will show once contexts can change.
- **Analyzer:** Records each use with the parameter's name and type (IR kind `input`). Rejects a name that isn't one of the operation's parameters (`RL2014`).
- **Not decided:** Reading the data inside an input, and changing it.
- **Feature:** [L003](../Features/FeatureMap.html#L003) · **Grammar:** [G-VAL-4](Grammar.md#g-val-4), [G-OP-2](Grammar.md#g-op-2) · **Since:** 0.1

---

## Capabilities

### S-CAP-1

**External operations**

- **Rule:** An operation that a capability declares without logic is external. It qualifies like any other operation. When it occurs, the target's binding for that capability performs it, and receives the values of the contexts the operation requires. The program waits until the binding has finished.
- **Example:** `Write Console Message` is external. One target's binding prints the text, and another's could show a dialog.
- **Details:** An application's own operation without logic isn't external. It occurs, and does nothing. A missing or failing binding is [S-ERR-1](#s-err-1).
- **Why:** The declaration says in Rede *when* the operation occurs and *what it receives*. Only *what it does* depends on the target.
- **Analyzer:** Marks external operations (IR: `isExternal`).
- **Not decided:** How a binding affects a program's state, until console input is designed. The direction is that a binding creates a context, or changes one it was given, and the runtime resolves that with a new evaluation. Until then, a binding can't affect state.
- **Feature:** [L004](../Features/FeatureMap.html#L004) · **Grammar:** [G-OP-1](Grammar.md#g-op-1) · **Since:** 0.1

---

## Running

### S-ORD-1

**Order among operations**

- **Rule:** When several operations occur for the same reason (at startup, or for one `evaluate`), their order is unspecified. It must be the same every time the same compiled program runs.
- **Example:** If two operations both require a `Console Message`, evaluating one performs both. Which is first isn't defined, but it doesn't change from one run to the next.
- **Details:** Programs must not rely on the order they observe. Another version of a tool, or a change elsewhere in the program, may change it. Every operation finishes before the next begins ([S-CONC-1](#s-conc-1)).
- **Why:** A program that doesn't state an order says that the order doesn't matter to it.
- **Analyzer:** Nothing yet, since source can't state an order.
- **Not decided:** Stating an order with `before` and `after`, planned as [L005](../Features/FeatureMap.html#L005).
- **Feature:** [L005](../Features/FeatureMap.html#L005) · **Grammar:** none yet · **Since:** 0.1

### S-CONC-1

**One operation at a time**

- **Rule:** Operations never run at the same time. When an operation evaluates something, it pauses until everything it caused has finished, and then continues.
- **Details:** A binding may work asynchronously inside. The program still waits for it.
- **Feature:** [L003](../Features/FeatureMap.html#L003) · **Grammar:** [G-EVAL-1](Grammar.md#g-eval-1) · **Since:** 0.1

### S-TERM-1

**Evaluations that never end**

- **Rule:** Operations may cause each other without end, and such a program is valid. A runtime may limit how deep evaluations nest. When the limit is reached, the program must stop as in [S-ERR-1](#s-err-1), with an error that says the limit was reached and names the operations involved.
- **Details:** The limit isn't part of the language, so programs must not rely on a particular one.
- **Analyzer:** Doesn't look for cycles.
- **Feature:** [L003](../Features/FeatureMap.html#L003) · **Grammar:** [G-EVAL-1](Grammar.md#g-eval-1) · **Since:** 0.1

### S-ERR-1

**A binding that fails or is missing**

- **Rule:** If an external operation occurs and has no binding, or its binding fails, the program stops. No other operation occurs, and the operations in progress don't continue. The runtime must report the failure as an error that names the operation, its capability and, when known, the place in the source that led to it.
- **Details:** What already happened isn't undone. A missing binding is an error only if its operation occurs, although a runtime may warn about it earlier.
- **Not decided:** A way for a program to respond to a failure itself.
- **Feature:** [L004](../Features/FeatureMap.html#L004) · **Grammar:** [G-OP-1](Grammar.md#g-op-1) · **Since:** 0.1
