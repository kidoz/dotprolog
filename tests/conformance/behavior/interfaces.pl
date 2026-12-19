% Keep the interfaces available when either body is compiled first.
:- module(behavior_source).
:- export([pick/1, late/1, invalid/0, guarded/0, current_item/1, change/0, imported/1, token//1,
           value_of/2, quotient/1, signal/1, group_value/2, take_ticket/1,
           fixture_path/2, open_fixture/3, emit_text/1, emit_bytes/1, emit_terms/1]).
:- end_module(behavior_source).
:- module(behavior_client).
:- export([direct_cut/1, opaque_cut/1, redo_throw/1, deferred_error/1, unreachable/1,
           negation/1, conditional/1, failed_unification/1,
           snapshot/1, fresh/1, module_lookup/1, grammar/1, mismatch/1,
           wide_product/1, negative_divisor/1, division_examples/1,
           magnitude/1, fraction_parts/1, rounding/1, binary_ties/1,
           signed_bits/1, extrema/1, roots/1, angles/1, exp_log/1,
           unbound_operand/1, bad_operand/1, bad_bit_operand/1, float_limits/1,
           division_redo/1, nested_unwind/1, branch_rollback/1, once_scope/1,
           then_scope/1, collected/1, witness_groups/1, ticket_redo/1,
           ticket_empty/1, text_input/1, text_end/1, binary_input/1, input_redo/1, past_end/1,
           append_reset/1, text_output/1, binary_output/1, term_output/1,
           term_input/1, converted_input/1, input_errors/1, invalid_utf8/1,
           position_errors/1, open_errors/1]).
:- end_module(behavior_client).
