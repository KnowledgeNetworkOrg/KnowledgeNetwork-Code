// A stand-in for a coding agent: newline-delimited JSON on standard output, written on a
// timer rather than all at once, and deliberately awkward in every way the real reader has
// to survive.
//
// Run as: node fake-agent.js
// Exits with code 3, so a test can tell a reported exit code from a default one.

const emit = (o) => process.stdout.write(JSON.stringify(o) + '\n');

emit({ type: 'system', subtype: 'init', model: 'stand-in' });

setTimeout(() => emit({ type: 'assistant', text: 'starting work' }), 150);

// A single record far larger than the reader's buffer, so it is guaranteed to span several
// reads. A reader that assumed one write arrives as one read would truncate this.
setTimeout(() => emit({ type: 'user', kind: 'tool_result', payload: 'x'.repeat(40000) }), 300);

// One record written as two pieces with a gap between them, so the reader is holding half a
// line and has to wait for the other half rather than emitting what it has.
setTimeout(() => process.stdout.write('{"type":"assistant","half":'), 450);
setTimeout(() => process.stdout.write('"reassembled"}\n'), 650);

// Not JSON at all.
setTimeout(() => process.stdout.write('this line is not json\n'), 800);

// Lines carrying nothing.
setTimeout(() => process.stdout.write('\n   \n'), 850);

setTimeout(() => process.stderr.write('a complaint on standard error\n'), 900);

// A final record with no trailing newline, then a non-zero exit.
setTimeout(() => {
  process.stdout.write(JSON.stringify({ type: 'result', subtype: 'success' }));
  process.exit(3);
}, 1050);
