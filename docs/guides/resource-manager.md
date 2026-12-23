# Resource manager guide

You own the equipment catalogue and its allocations.

1. **Catalogue:** categories and items (name, SKU, daily rate, stock). Serialized items have individual **units** (serial numbers, status: Available, Maintenance, Damaged, Lost, Retired).
2. **Stock:** *Adjust stock* records a reason; every change is audited. If stock falls below what is already promised, a **shortage** warning appears and the affected organizers are notified.
3. **Allocations:** organizers request items for an event window; availability is calculated exactly for the whole window. *Confirm* makes a request firm; *Release* frees it; unconfirmed holds expire.
4. **Movements:** record items going out, coming back, lost or damaged against an allocation.
5. **Shortage report:** the dates and items where demand exceeds stock, so you can buy, hire or move bookings.
