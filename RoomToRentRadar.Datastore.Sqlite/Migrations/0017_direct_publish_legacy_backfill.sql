-- T08.11 (ADR-011 revised 2026-12-08, BR-LST-04/05): retire the pre-publish listing queue.
-- Only legacy rows in the retired queue are moved; already-published rows and their timestamps stay untouched.
-- The listing is NOT auto-published: a verified landlord must explicitly call republishListing.
UPDATE Rooms
SET Status = 'Unpublished',
    NeedsReReview = 0,
    Version = Version + 1
WHERE Status IN ('PendingReview', 'Rejected');
