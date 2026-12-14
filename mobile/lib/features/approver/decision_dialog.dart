import 'package:flutter/material.dart';

import '../../core/network/api_exception.dart';
import 'approver_repository.dart';

/// Collects the comment of a decision (and, for an override, the decision itself). Stays open with the API's answer
/// when the decision is refused.
class DecisionDialog extends StatefulWidget {
  const DecisionDialog({super.key, required this.kind, required this.onSubmit, this.isOverride = false});

  final DecisionKind kind;
  final bool isOverride;
  final Future<void> Function(DecisionKind kind, String comment) onSubmit;

  @override
  State<DecisionDialog> createState() => _DecisionDialogState();
}

class _DecisionDialogState extends State<DecisionDialog> {
  final _form = GlobalKey<FormState>();
  final _comment = TextEditingController();
  late DecisionKind _kind = widget.kind;
  String? _error;
  bool _busy = false;

  @override
  void dispose() {
    _comment.dispose();
    super.dispose();
  }

  Future<void> _send() async {
    if (!_form.currentState!.validate()) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await widget.onSubmit(_kind, _comment.text);
      if (mounted) Navigator.pop(context, true);
    } on ApiException catch (e) {
      if (mounted) {
        setState(() {
          _error = e.message;
          _busy = false;
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    final required = widget.isOverride || _kind != DecisionKind.approve;
    return AlertDialog(
      scrollable: true,
      title: Text(widget.isOverride ? 'Override the approval' : _kind.label),
      content: Form(
        key: _form,
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            if (widget.isOverride) ...[
              Text(
                'An override decides the request on its own, without the required approvals. It is recorded in the '
                'audit log under your name.',
                style: TextStyle(color: colors.error),
              ),
              const SizedBox(height: 8),
              DropdownButtonFormField<DecisionKind>(
                initialValue: _kind,
                isExpanded: true,
                decoration: const InputDecoration(labelText: 'Decision'),
                items: [for (final k in DecisionKind.values) DropdownMenuItem(value: k, child: Text(k.label))],
                onChanged: (k) => setState(() => _kind = k!),
              ),
              const SizedBox(height: 12),
            ],
            if (_error != null) Text(_error!, style: TextStyle(color: colors.error)),
            TextFormField(
              controller: _comment,
              minLines: 2,
              maxLines: 5,
              decoration: InputDecoration(
                labelText: widget.isOverride ? 'Reason' : (required ? 'Comment' : 'Comment (optional)'),
                errorMaxLines: 3,
              ),
              validator: (v) => commentProblem(_kind, v ?? '', override: widget.isOverride),
            ),
          ],
        ),
      ),
      actions: [
        TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Cancel')),
        FilledButton(onPressed: _busy ? null : _send, child: Text(widget.isOverride ? 'Override' : 'Confirm')),
      ],
    );
  }
}
