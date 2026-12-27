# Rede Execution Semantics

What a Rede program does when it runs. [Grammar.md](Grammar.md) defines how programs are written, [Glossary.md](Glossary.md) defines the words, and the [feature map](../Features/FeatureMap.html) describes how each part is built.

**Every target runtime must behave as these rules say.** "Must", "may" and "never" are meant exactly. Two runtimes may differ only where a rule says that something is unspecified or left to the runtime.

## Rules at a glance

| Rule | In one line |
|---|---|
| [S-MODEL-1](#s-model-1) | Contexts are state and can be evaluated. Records are plain data and can't. |
| [S-STATE-1](#s-state-1) | Every data value has a default. There is no null. |
| [S-NUM-1](#s-num-1) | A `Num` is an exact number of any size. *(0.2)* |
| [S-DATA-1](#s-data-1) | Reading a context or record gives its current data. *(0.2)* |
| [S-DATA-2](#s-data-2) | `is` changes the context itself, and everyone who has it sees that. *(0.2)* |
| [S-DATA-3](#s-data-3) | Records, numbers and text are copied. Contexts are shared. *(0.2)* |
| [S-NEW-1](#s-new-1) | A type's name makes a new instance, and a named value lasts until its operation ends. *(0.2)* |
| [S-NUM-2](#s-num-2) | Arithmetic is exact, except that endless quotients keep 34 digits. *(0.2)* |
| [S-NUM-3](#s-num-3) | Arithmetic on a context gives a new one, with its other data copied. *(0.2)* |
| [S-TEXT-1](#s-text-1) | Text can contain values, written the same way on every target. *(0.2)* |
| [S-TO-1](#s-to-1) | `to` turns a number into text. *(0.2)* |
| [S-INIT-1](#s-init-1) | Operations qualified `when initialized` occur once, at startup. |
| [S-INIT-2](#s-init-2) | An application can be started with contexts, which decide what occurs at startup. *(0.2)* |
| [S-EVAL-1](#s-eval-1) | `evaluate` performs every operation the context qualifies, and waits for them. |
| [S-EVAL-2](#s-eval-2) | Contexts evaluated together qualify operations that require exactly those contexts. |
| [S-WHEN-1](#s-when-1) | A condition is checked when the operation's turn comes. *(0.2)* |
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
- **In 0.2** says what the next language version changes. Those rules, and the ones marked 0.2, are specified but not built yet.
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
- **In 0.2:** contexts can change ([S-DATA-2](#s-data-2)). What reacts to a change is still not decided.
- **Feature:** [L001](../Features/FeatureMap.html#L001) · **Grammar:** [G-DATA-1](Grammar.md#g-data-1), [G-DATA-2](Grammar.md#g-data-2) · **Since:** 0.1

### S-STATE-1

**Every data value has a default**

- **Rule:** A new instance starts with every data value at its default: the stand-in if one is written, and otherwise the default of its type. `Num` defaults to `0` and `String` to `""`. A record defaults to an instance with all of its own values at their defaults. There is no null.
- **Example:** With `Position :: Num, Num : context x[-1], y.`, a new `Position` has `x` at `-1` and `y` at `0`.
- **Details:** Records can't contain themselves, so working out a default always ends.
- **Analyzer:** Records each field's default in the IR. A field without one there takes its record type's default. Rejects a stand-in that doesn't suit the type (`RL2006`).
- **Not decided:** Whether a type for "possibly no value" will exist.
- **In 0.2:** what a `Num` can hold is [S-NUM-1](#s-num-1), and an instance can be made with other values than its defaults ([S-NEW-1](#s-new-1)).
- **Feature:** [L001](../Features/FeatureMap.html#L001) · **Grammar:** [G-DATA-3](Grammar.md#g-data-3), [G-DATA-4](Grammar.md#g-data-4) · **Since:** 0.1

### S-NUM-1

**Numbers**

- **Rule:** A `Num` is an exact decimal number: an optional sign, any number of digits, and optionally a decimal point with any number of digits after it. It has no largest or smallest value. Only the value counts, so `1.0` and `1` are the same `Num`.
- **Example:** `0.1 + 0.2` is exactly `0.3`.
- **Details:** A runtime may store numbers however it likes, as long as a program can't tell. Running out of memory is a failure of the runtime, not a result.
- **Why:** An approximate number would make exact results inexact without saying so. A type for those can be added separately.
- **Analyzer:** Records each number in the shortest form that keeps its value: `2.50` becomes `2.5`, and `1.0` becomes `1`.
- **Feature:** [L008](../Features/FeatureMap.html#L008) · **Grammar:** [G-LEX-3](Grammar.md#g-lex-3), [G-VAL-1](Grammar.md#g-val-1) · **Since:** 0.2, specified and not built yet

### S-DATA-1

**Reading data**

- **Rule:** `value(name)` gives the data called `name` as it is at that moment. Where a number or text is needed, a context or record gives its primary value, also as it is at that moment.
- **Example:** In `order(total) is 5, evaluate order(total) to Console Message`, the message is `5`.
- **Details:** Reading never changes anything and never makes an operation occur. A record that is read is a copy ([S-DATA-3](#s-data-3)).
- **Analyzer:** Finds the data by name, and records every read of a primary value as a read.
- **Feature:** [L014](../Features/FeatureMap.html#L014) · **Grammar:** [G-VAL-6](Grammar.md#g-val-6) · **Since:** 0.2, specified and not built yet

### S-DATA-2

**Changing data**

- **Rule:** `target is value` works out the value, and then sets the target to it. Every operation that has the context sees the change from then on. A context changed by its name alone gets a new primary value, and its other data stay as they are. If the value is a context or record and the target needs its primary value, that is what is used.
- **Example:** `Total Order : operation <order>? order(total) is order(quantity) * order(price)` changes the order that was evaluated, so whoever evaluated it can read `total` afterwards.
- **Details:** With several targets, every value is worked out first, and then they are set from left to right. `itself` is the target's value before the change. A change doesn't make any operation occur. A name never moves to another context.
- **Analyzer:** Rejects a value that doesn't suit the target (`RL2011`), and a context without a primary value changed by its name alone (`RL2010`).
- **Not decided:** Whether something can react to a change. The book's behaviors do.
- **Feature:** [L015](../Features/FeatureMap.html#L015) · **Grammar:** [G-IS-1](Grammar.md#g-is-1) · **Since:** 0.2, specified and not built yet

### S-DATA-3

**Copying and sharing**

- **Rule:** Giving a record, number or text to a name, to data or to a new instance copies it. Changing one copy never changes another. A context is never copied by being named or evaluated: every name for it is the same context.
- **Example:** After `segment(start) is other(start)`, `segment(start)(x) is 5` leaves `other` as it was.
- **Details:** Records inside a record are copied with it. A runtime may avoid the actual copying, as long as a program can't tell.
- **Analyzer:** Nothing. The type says which applies.
- **Feature:** [L015](../Features/FeatureMap.html#L015) · **Grammar:** [G-IS-1](Grammar.md#g-is-1), [G-IS-2](Grammar.md#g-is-2) · **Since:** 0.2, specified and not built yet

### S-NEW-1

**New instances and named values**

- **Rule:** Naming a type creates a new instance, with the given data set and the rest at their defaults ([S-STATE-1](#s-state-1)). `Num` alone is `0`, and `String` alone is empty. `name is value` names the value until the operation has finished. Nothing outside the operation can use the name.
- **Example:** `evaluate order is Order [price[5]], evaluate order(price) to Console Message` evaluates one `Order`, and then a message made from the same one.
- **Details:** The given values are worked out in the order written, before the instance is created. Each time an operation occurs it has names of its own, even when it causes itself. In `evaluate name is value`, the name is given before the evaluation begins.
- **Analyzer:** Rejects a use before the name exists (`RL2014`), and a later value of another type (`RL2011`).
- **Not decided:** How long a context lives once nothing can reach it. A program can't tell.
- **Feature:** [L016](../Features/FeatureMap.html#L016) · **Grammar:** [G-VAL-5](Grammar.md#g-val-5), [G-IS-2](Grammar.md#g-is-2) · **Since:** 0.2, specified and not built yet

---

## Working out values

### S-NUM-2

**Arithmetic**

- **Rule:** `+`, `-`, `*` and `-a` give exact results. `a / b` gives the exact quotient if its digits end, and otherwise the quotient rounded to the nearest number with 34 significant digits. `a % b` is `a - b * q`, where `q` is the exact value of `a / b` rounded down to a whole number. Dividing by zero in an operation's logic, with `/` or `%`, stops the program as in [S-ERR-1](#s-err-1).
- **Example:** `7 / 2` is `3.5`, `1 / 3` is `0.` followed by 34 threes, `-7 % 2` is `1`, and `7.5 % 2` is `1.5`.
- **Details:** The left side is worked out before the right. `(a - a % b) / b` is the whole-number quotient, rounded down. The runtime chooses how it reports a division by zero, but must name the operation and, when known, the place in the source. In a condition, see [S-WHEN-1](#s-when-1).
- **Analyzer:** Rejects dividing by a written `0`.
- **Not decided:** A way for a program to respond to a division by zero.
- **Feature:** [L013](../Features/FeatureMap.html#L013) · **Grammar:** [G-VAL-7](Grammar.md#g-val-7) · **Since:** 0.2, specified and not built yet

### S-NUM-3

**Arithmetic on contexts and records**

- **Rule:** The result has the type of the left side. If that is a context or record, the result is a new instance, whose primary value is the result and whose other data are copied from the left side. Neither side changes. With `+`, the same holds for text.
- **Example:** If `score` is a `Score`, `evaluate score + 1` evaluates a new `Score`, and `score` is as it was.
- **Details:** In `1 + score`, the left side is a `Num`, so the result is too. In `score + 1 + 2`, each step gives a new instance, and only the last can be noticed.
- **Analyzer:** Records the type of every result, so a runtime never has to work it out.
- **Feature:** [L013](../Features/FeatureMap.html#L013) · **Grammar:** [G-VAL-7](Grammar.md#g-val-7) · **Since:** 0.2, specified and not built yet

### S-TEXT-1

**Text with values**

- **Rule:** Values in text are worked out from left to right when the text is made, and then written into it. A `String` is written as it is. A `Num` is written in digits, with `-` in front if it is negative, and with a decimal point only if it isn't a whole number. There are no zeros at the end after a decimal point, no exponent, no separators, and at least one digit before the point. `+` joins two texts.
- **Example:** `"\(1.50 * 2) and \(-0.5)"` is `3 and -0.5`.
- **Details:** A later change to a value doesn't change text already made. The language or region of the computer makes no difference.
- **Analyzer:** Records the parts of the text in order, with each conversion from a number.
- **Not decided:** Formats, such as a fixed number of digits.
- **Feature:** [L017](../Features/FeatureMap.html#L017) · **Grammar:** [G-LEX-5](Grammar.md#g-lex-5), [G-VAL-7](Grammar.md#g-val-7) · **Since:** 0.2, specified and not built yet

### S-TO-1

**`to`: converting**

- **Rule:** `value to String` is the number written as in [S-TEXT-1](#s-text-1). `value to Type` is that text as the primary value of a new `Type`, with its other data at their defaults, as `as` would make it ([S-AS-1](#s-as-1)).
- **Example:** `7 to Console Message` is a `Console Message` whose text is `7`.
- **Details:** A context or record that is converted gives its primary value. It isn't changed.
- **Analyzer:** Rejects any other conversion.
- **Feature:** [L018](../Features/FeatureMap.html#L018) · **Grammar:** [G-VAL-8](Grammar.md#g-val-8) · **Since:** 0.2, specified and not built yet

---

## Causing operations

### S-INIT-1

**`when initialized`: operations at startup**

- **Rule:** When the application starts, every operation qualified `when initialized` occurs once. The program ends when they, and everything they caused, have finished.
- **Example:** `Output Hello World :: operation when initialized? evaluate "Hello World!" as Console Message.` occurs once, at startup.
- **Details:** Several operations can be qualified this way, and their order follows [S-ORD-1](#s-ord-1). Repeating `when initialized` on one operation doesn't make it occur twice. A program without any does nothing.
- **Analyzer:** Records the qualification. Rejects one on an operation with parameters (`RL2013`), since nothing can supply contexts at startup yet.
- **Not decided:** Startup contexts are planned as [L009](../Features/FeatureMap.html#L009). An operation will then occur only if the application was started with the contexts it requires.
- **In 0.2:** an application can be started with contexts ([S-INIT-2](#s-init-2)).
- **Feature:** [L002](../Features/FeatureMap.html#L002) · **Grammar:** [G-OP-3](Grammar.md#g-op-3) · **Since:** 0.1

### S-INIT-2

**Starting with contexts**

- **Rule:** An application can be started with contexts, at most one of each type. Every operation that is `when initialized` occurs once if each context it requires was given and its other qualifications hold, even if more contexts were given. Before anything occurs, the runtime must check that each context is declared by the program and that its values suit its data. If not, the application must not start, and the error must say why.
- **Example:** Started with `Settings` and `Production`, a program performs the operations that require nothing, only `Settings`, only `Production`, or both.
- **Details:** This is looser than `evaluate`, which needs an exact match ([S-EVAL-2](#s-eval-2)). Operations that require the same context are given the same one. Data without a given value start at their defaults. Giving a context doesn't evaluate it.
- **Why:** Several operations can then respond to different parts of what an application was started with. Conditions can keep them apart where they shouldn't overlap.
- **Analyzer:** Records what each operation requires. Rejects an operation that is `when initialized` and requires two contexts of one type (`RL2013`).
- **Not decided:** How the contexts are passed. That belongs to each runtime.
- **Feature:** [L009](../Features/FeatureMap.html#L009) · **Grammar:** [G-OP-3](Grammar.md#g-op-3) · **Since:** 0.2, specified and not built yet

### S-EVAL-1

**Evaluating a context**

- **Rule:** `evaluate` performs every operation that the evaluated context qualifies, each once, and waits until all of them have finished. An operation qualifies when it requires exactly one context, of the evaluated context's type, and its qualifications hold. If none qualifies, nothing happens, and that isn't an error.
- **Example:** `evaluate "Hello World!" as Console Message` performs `Write Console Message : operation <message>`, and only then does the evaluating operation continue.
- **Details:** What a performed operation evaluates is waited for in the same way, however deep it goes. `when initialized` holds only at startup, so an operation qualified by it never occurs because of an `evaluate`.
- **Why:** An operation says what it applies to and when. Adding one never means changing the code that causes it to occur.
- **Analyzer:** Records what each operation requires and what each `evaluate` evaluates.
- **Not decided:** An `evaluate` that doesn't wait (the book's `\evaluate`), and one that depends on whether another performed anything (`or`, `and`).
- **In 0.2:** qualifications can be conditions, which are checked as [S-WHEN-1](#s-when-1) says.
- **Feature:** [L003](../Features/FeatureMap.html#L003) · **Grammar:** [G-EVAL-1](Grammar.md#g-eval-1), [G-OP-2](Grammar.md#g-op-2) · **Since:** 0.1

### S-EVAL-2

**Evaluating several contexts together**

- **Rule:** `evaluate <a, b>` performs every operation that requires exactly the evaluated contexts: the same types, and as many of each. The order in the brackets doesn't affect which operations qualify. When several contexts have the same type, they go to that type's parameters in the order written. Everything else is as in [S-EVAL-1](#s-eval-1).
- **Example:** `evaluate <"Welcome!" as Console Message, "Ada" as Visitor>` performs `Greet Visitor :: greets a Visitor with a Console Message : operation <visitor, greeting>`.
- **Details:** An operation that requires only some of the contexts doesn't occur, and neither does one that requires more. All of the contexts are created, in the order written, before any operation occurs. `evaluate <a>` means the same as `evaluate a`.
- **Analyzer:** Records the contexts in the order written (IR kind `operable`). Rejects a value that isn't a context (`RL2012`).
- **Feature:** [L007](../Features/FeatureMap.html#L007) · **Grammar:** [G-VAL-3](Grammar.md#g-val-3), [G-OP-2](Grammar.md#g-op-2) · **Since:** 0.1

### S-WHEN-1

**Conditions**

- **Rule:** An operation occurs only if all of its conditions hold. They are checked when its turn comes, after every operation before it has finished, and with the data as they are then. `=` holds for equal numbers, or for text with exactly the same characters. If working out a condition divides by zero, the operation doesn't occur, even with `not`, and that isn't an error.
- **Example:** If two operations require a `Count` and the first sets it to `0`, a second with `when count > 0` doesn't occur.
- **Details:** This is meant: a change to a context affects the operations still waiting for their turn. An operation that must not be affected can be given a new context instead. Which operation goes first follows [S-ORD-1](#s-ord-1). Checking a condition never changes anything.
- **Why:** The book's operations wait for others to fill in a context before they check it.
- **Analyzer:** Rejects comparing values of different kinds.
- **Feature:** [L010](../Features/FeatureMap.html#L010) · **Grammar:** [G-OP-4](Grammar.md#g-op-4) · **Since:** 0.2, specified and not built yet

### S-AS-1

**`as`: a value as a context**

- **Rule:** `value as Context` creates a new instance of the context. Its primary value is the value, and its other data are at their defaults ([S-STATE-1](#s-state-1)). The instance exists before the statement that uses it acts on it.
- **Example:** `"Hello World!" as Console Message` is a `Console Message` whose primary value is `Hello World!`.
- **Details:** Each time it runs, `as` creates another instance, even for the same value.
- **Analyzer:** Rejects an unknown name (`RL2008`), something other than a context (`RL2009`), a context without a primary value (`RL2010`), and a value that doesn't suit it (`RL2011`).
- **Not decided:** How long the instance lives after the statement and everything it caused.
- **In 0.2:** `as` can also make a record.
- **Feature:** [L003](../Features/FeatureMap.html#L003) · **Grammar:** [G-VAL-2](Grammar.md#g-val-2) · **Since:** 0.1

### S-INPUT-1

**An operation's input contexts**

- **Rule:** When an operation occurs, each of its parameters names the context it was given ([S-EVAL-1](#s-eval-1), [S-EVAL-2](#s-eval-2)). Using that name in the operation's logic gives that same instance, never a copy or a new one. It stays available until the operation has finished.
- **Example:** `Say Together :: Console Message with Console Message : operation <a, b>? evaluate a, evaluate b.` occurs when two messages are evaluated together. It evaluates the first alone, waits for everything that causes, and then evaluates the second alone.
- **Details:** An input can be used any number of times, or not at all. Evaluating it follows the same rules as evaluating any context, so an operation that requires only a `Console Message` and evaluates it causes itself, without end ([S-TERM-1](#s-term-1)). In `evaluate <a, a>`, the one instance counts as two contexts, and both parameters are given it.
- **Why:** Other operations have to see the context that was evaluated, and not one that only looks like it. The difference will show once contexts can change.
- **Analyzer:** Records each use with the parameter's name and type (IR kind `input`). Rejects a name that isn't one of the operation's parameters (`RL2014`).
- **Not decided:** Reading the data inside an input, and changing it.
- **In 0.2:** an input's data can be read ([S-DATA-1](#s-data-1)) and changed ([S-DATA-2](#s-data-2)).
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
- **In 0.2:** operations can change contexts that others were given, so an unspecified order can now change a result.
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
