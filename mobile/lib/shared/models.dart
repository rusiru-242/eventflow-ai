/// One page of an API list.
class Paged<T> {
  const Paged(this.items, this.page, this.totalPages, this.totalCount);

  factory Paged.fromJson(Map<String, dynamic> j, T Function(Map<String, dynamic>) item) => Paged(
    (j['items'] as List).cast<Map<String, dynamic>>().map(item).toList(),
    j['page'] as int,
    j['totalPages'] as int,
    j['totalCount'] as int,
  );

  final List<T> items;
  final int page;
  final int totalPages;
  final int totalCount;

  bool get hasMore => page < totalPages;
}
